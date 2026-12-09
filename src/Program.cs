using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Shell;
using System.Windows.Markup;
using Microsoft.Win32;

namespace NasSpeedMonitor;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if(args.Length==1 && args[0]=="--prepare-engine")
        {
            try{EngineProvisioner.PrepareAsync().GetAwaiter().GetResult();return 0;}
            catch{return 1;}
        }
        if(args.Length==4 && args[0]=="--apply-update"){SelfUpdate.Apply(args);return 0;}
        if(args.Length==3 && args[0]=="--finish-update")SelfUpdate.CleanupLater(args[1],args[2]);
        if(args.Length==1&&args[0]=="--ui-smoke-test")
        {
            try
            {
                var app=new Application();
                var w=new MainWindow(true);
                w.Show();w.UpdateLayout();
                w.Dispatcher.Invoke(()=>{},System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                w.Close();return 0;
            }
            catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
        }
        return new Application().Run(new MainWindow());
    }
}
public record TargetProfile(string Name,string Host,string Port);
public record Settings(string Host = "", string Port = "5201", string Seconds = "10", string Engine = "", List<TargetProfile>? Profiles = null, string SelectedName = "", string SpeedUnit = "Gbps", string ServerPort = "5201", bool ServerAutoStart = false, string ClientAdapterId = "", List<string>? ServerAdapterIds = null);
public sealed class MainWindow : Window
{
    static Brush Paint(string hex)=>(Brush)new BrushConverter().ConvertFromString(hex)!;
    static readonly Brush Bg = Paint("#25252d");
    static readonly Brush Chrome = Paint("#342d40");
    static readonly Brush Frame = Paint("#776587");
    static readonly Brush FieldBg = Paint("#302e39");
    static readonly Brush FieldEdge = Paint("#61586e");
    static readonly Brush ControlsBg = Paint("#2c2935");
    static readonly Brush Panel = new SolidColorBrush(Color.FromRgb(30,40,54));
    static readonly Brush Muted = new SolidColorBrush(Color.FromRgb(167,182,200));
    static readonly Brush Blue = new SolidColorBrush(Color.FromRgb(77,169,255));
    static readonly Brush Green = new SolidColorBrush(Color.FromRgb(45,211,169));
    static readonly string SettingsPath = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"NAS-Speed-Monitor","settings.json");
    readonly TextBox host = new(), port = new(), seconds = new(), targetName = new();
    bool preparingEngine;
    readonly ServerGroup listener=new();
    string clientAdapterId="";
    List<string> serverAdapterIds=new();
    string serverPort="5201";
    bool serverAutoStart;
    bool exiting;
    readonly TextBlock addressHint=new(){Foreground=Muted,FontSize=12,Margin=new Thickness(4,2,0,4)};
    bool optionsOpen;
    readonly ComboBox targets = new(){MinWidth=150,Margin=new Thickness(0,3,6,3),Padding=new Thickness(6),DisplayMemberPath="Name"};
    readonly Grid profileRow = new(){Margin=new Thickness(0,0,0,6)};
    readonly List<TargetProfile> profiles = new();
    bool refreshingProfiles;
    bool useMbps;
    readonly Button mbpsButton=new(){Content="Mbps"},gbpsButton=new(){Content="Gbps"};
    readonly TextBlock status = new(){Text="상대 NAS 또는 컴퓨터의 주소를 선택하세요.",Foreground=Muted,TextWrapping=TextWrapping.Wrap};
    readonly TextBlock summary = new(){Foreground=Brushes.White,TextWrapping=TextWrapping.Wrap};
    readonly Gauge up = new("업로드  ·  PC → NAS",Blue), down = new("다운로드  ·  NAS → PC",Green);
    readonly Plot plot = new();
    readonly List<Button> starts = new();
    readonly Button stop = new(){Content="중단",IsEnabled=false};
    CancellationTokenSource? active;
    readonly List<(double Time,double Rate)> upSamples = new(), downSamples = new();
    public MainWindow(bool smokeTest=false)
    {
        Title=$"NAS Speed Monitor v{SelfUpdate.Current.ToString(3)}"; Width=840; Height=830; MinWidth=680; MinHeight=720;
        Background=Bg; Foreground=Brushes.White; FontFamily=new FontFamily("Malgun Gothic"); FontSize=14;
        Icon=AppTheme.AppIcon;
        WindowStartupLocation=WindowStartupLocation.CenterScreen;
        WindowStyle=WindowStyle.None;ResizeMode=ResizeMode.CanResize;
        WindowChrome.SetWindowChrome(this,new WindowChrome{CaptionHeight=34,ResizeBorderThickness=new Thickness(6),GlassFrameThickness=new Thickness(0),CornerRadius=new CornerRadius(12),UseAeroCaptionButtons=false});
        var shell=new DockPanel{LastChildFill=true,Background=Bg};
        var titleBar=BuildTitleBar();DockPanel.SetDock(titleBar,Dock.Top);shell.Children.Add(titleBar);
        var root=new DockPanel{Margin=new Thickness(14,10,14,12)};shell.Children.Add(root);
        var inner=new Border{BorderBrush=Paint("#e7e1ed"),BorderThickness=new Thickness(2),CornerRadius=new CornerRadius(10),Background=Bg,Child=shell};
        var frame=new Border{BorderBrush=Paint("#141219"),BorderThickness=new Thickness(2),CornerRadius=new CornerRadius(12),Background=Bg,Child=inner};
        void UpdateFrame()
        {
            bool max=WindowState==WindowState.Maximized;
            frame.BorderThickness=inner.BorderThickness=max?new Thickness(0):new Thickness(2);
            frame.CornerRadius=new CornerRadius(max?0:12);inner.CornerRadius=new CornerRadius(max?0:10);
            if(shell.ActualWidth>0&&shell.ActualHeight>0)
                shell.Clip=new RectangleGeometry(new Rect(0,0,shell.ActualWidth,shell.ActualHeight),max?0:8,max?0:8);
        }
        shell.SizeChanged+=(_,_)=>UpdateFrame();
        StateChanged+=(_,_)=>UpdateFrame();
        Content=frame;
        var top=new StackPanel(); DockPanel.SetDock(top,Dock.Top); root.Children.Add(top);
        StyleTargetCombo(targets);
        profileRow.Margin=new Thickness(0,0,0,2);
        profileRow.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(3,GridUnitType.Star)});
        profileRow.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
        profileRow.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        var targetList=new StackPanel();
        targetList.Children.Add(new TextBlock{Text="측정 대상",Foreground=Paint("#c7b9d5"),FontSize=12});
        targetList.Children.Add(targets);profileRow.Children.Add(targetList);
        Field(profileRow,1,"측정 시간 (초)",seconds);
        var units=new StackPanel();
        units.Children.Add(new TextBlock{Text="속도 단위",Foreground=Paint("#c7b9d5"),FontSize=12});
        var unitRow=new StackPanel{Orientation=Orientation.Horizontal};
        StyleButton(mbpsButton);StyleButton(gbpsButton);
        mbpsButton.MinWidth=76;gbpsButton.MinWidth=76;
        mbpsButton.Height=gbpsButton.Height=32;
        mbpsButton.Margin=gbpsButton.Margin=new Thickness(3,3,0,3);
        mbpsButton.Click+=(_,_)=>SetUnit(true,true);
        gbpsButton.Click+=(_,_)=>SetUnit(false,true);
        unitRow.Children.Add(mbpsButton);unitRow.Children.Add(gbpsButton);units.Children.Add(unitRow);
        Grid.SetColumn(units,2);profileRow.Children.Add(units);
        targets.SelectionChanged+=(_,_)=>{if(!refreshingProfiles&&targets.SelectedItem is TargetProfile item){LoadProfile(item);Save();}};
        var settingsPanel=new StackPanel();settingsPanel.Children.Add(profileRow);settingsPanel.Children.Add(addressHint);
        top.Children.Add(new Border{Background=ControlsBg,BorderBrush=FieldEdge,BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(8),Padding=new Thickness(10,8,10,4),Margin=new Thickness(0,0,0,5),Child=settingsPanel});
        var bottom=new StackPanel(); DockPanel.SetDock(bottom,Dock.Bottom);root.Children.Add(bottom);
        var statusPanel=new StackPanel{Margin=new Thickness(0,3,0,0)};
        statusPanel.Children.Add(summary);statusPanel.Children.Add(status);
        bottom.Children.Add(new Border{Background=ControlsBg,CornerRadius=new CornerRadius(5),Padding=new Thickness(9,6,9,6),Child=statusPanel});
        var buttons=new UniformGridCompat(5);bottom.Children.Add(buttons);
        foreach(var item in new[]{("업로드","up"),("다운로드","down"),("전체 측정","both"),("동시 측정","bidir")})
        {
            var mode=item.Item2;var b=Button(item.Item1,async ()=>await Run(mode));starts.Add(b);buttons.Children.Add(b);
        }
        StyleButton(stop,true);stop.Click+=(_,_)=>active?.Cancel();buttons.Children.Add(stop);
        var content=new Grid();content.RowDefinitions.Add(new RowDefinition{Height=new GridLength(4,GridUnitType.Star)});content.RowDefinitions.Add(new RowDefinition{Height=new GridLength(1.6,GridUnitType.Star)});
        var gauges=new Grid();gauges.ColumnDefinitions.Add(new ColumnDefinition());gauges.ColumnDefinitions.Add(new ColumnDefinition());
        gauges.Children.Add(Wrap(up));var db=Wrap(down);Grid.SetColumn(db,1);gauges.Children.Add(db);content.Children.Add(gauges);
        var graph=Wrap(plot);Grid.SetRow(graph,1);content.Children.Add(graph);root.Children.Add(content);
        try
        {
            var s=JsonSerializer.Deserialize<Settings>(File.ReadAllText(SettingsPath))??new();
            host.Text=s.Host;port.Text=s.Port;seconds.Text=s.Seconds;
            if(s.Profiles!=null)profiles.AddRange(s.Profiles.Where(x=>x!=null&&!string.IsNullOrWhiteSpace(x.Name)&&!string.IsNullOrWhiteSpace(x.Host)));
            // Migrate the old single address only when no profile list existed.
            if((s.Profiles==null||s.Profiles.Count==0)&&!string.IsNullOrWhiteSpace(s.Host))
                profiles.Add(new TargetProfile(s.Host,s.Host,s.Port));
            var selected=profiles.FirstOrDefault(x=>string.Equals(x.Name,s.SelectedName,StringComparison.OrdinalIgnoreCase));
            if(selected==null)selected=profiles.FirstOrDefault();
            RefreshProfiles(selected);
            if(selected!=null)LoadProfile(selected);else ClearTarget();
            useMbps=string.Equals(s.SpeedUnit,"Mbps",StringComparison.OrdinalIgnoreCase);
            serverPort=int.TryParse(s.ServerPort,out int sp)&&sp>=1&&sp<=65535?sp.ToString(CultureInfo.InvariantCulture):"5201";serverAutoStart=s.ServerAutoStart;clientAdapterId=s.ClientAdapterId??"";serverAdapterIds=s.ServerAdapterIds?.Distinct().ToList()??new();
        }
        catch{seconds.Text="10";RefreshProfiles(null);ClearTarget();}
        SetUnit(useMbps,false);
        if(!smokeTest){Closing+=(_,_)=>{exiting=true;active?.Cancel();listener.Stop();Save();};
        Loaded+=async (_,_)=>{await InitializeEngine();if(IsLoaded&&!exiting){if(serverAutoStart)_=listener.StartAsync(int.Parse(serverPort,CultureInfo.InvariantCulture),serverAdapterIds.ToArray());await CheckUpdate(false);}};}
    }
    UIElement BuildTitleBar()
    {
        var bar=new DockPanel{Height=34,Background=Chrome,LastChildFill=true};
        var buttons=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,5,0)};
        DockPanel.SetDock(buttons,Dock.Right);bar.Children.Add(buttons);
        string pinGeometry="M16,3 L8,3 9,10 5,14 5,16 19,16 19,14 15,10 Z M12,16 L12,21";
        string maxGeometry="M6,6 L18,6 18,18 6,18 Z";
        string restoreGeometry="M5,9 L15,9 15,19 5,19 Z M9,9 L9,5 19,5 19,15 15,15";
        System.Windows.Shapes.Path Glyph(string geometry)=>new(){Data=Geometry.Parse(geometry),Stroke=Paint("#dedbe5"),StrokeThickness=1.8,StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round,StrokeLineJoin=PenLineJoin.Round,Width=17,Height=17,Stretch=Stretch.Uniform};
        Button Caption(string geometry,string tip,Action action,bool close=false)
        {
            var b=new Button{Content=Glyph(geometry),ToolTip=tip,Width=34,Height=26,Focusable=false};
            StyleButton(b,false,true,close);b.Margin=new Thickness(1,0,1,0);b.Padding=new Thickness(0);
            WindowChrome.SetIsHitTestVisibleInChrome(b,true);
            System.Windows.Automation.AutomationProperties.SetName(b,tip);
            b.Click+=(_,_)=>action();buttons.Children.Add(b);return b;
        }
        Caption("M12,3 L14,3 15,6 18,7 21,6 22,9 20,12 21,15 22,16 20,19 17,18 14,20 14,22 10,22 9,19 6,18 3,19 1,16 4,13 3,10 1,8 3,5 6,6 9,5 10,3 Z M12,9 A3,3 0 1 0 12,15 A3,3 0 1 0 12,9","옵션",ShowOptions);
        var updateContent=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
        var downloadGlyph=Glyph("M12,3 L12,15 M7,10 L12,15 17,10 M4,16 L4,21 20,21 20,16");
        downloadGlyph.Width=15;downloadGlyph.Height=15;downloadGlyph.Margin=new Thickness(0,0,5,0);
        updateContent.Children.Add(downloadGlyph);
        updateContent.Children.Add(new TextBlock{Text="업데이트",FontSize=12,VerticalAlignment=VerticalAlignment.Center});
        var update=Caption("M12,3 L12,15 M7,10 L12,15 17,10 M4,16 L4,21 20,21 20,16","업데이트 확인",async ()=>await CheckUpdate(true));
        update.Content=updateContent;update.Width=86;update.Padding=new Thickness(5,0,5,0);
        buttons.Children.Remove(update);buttons.Children.Insert(0,update);
        Button? pin=null;
        pin=Caption(pinGeometry,"항상 위",()=>{
            Topmost=!Topmost;
            if(Topmost){pin!.Background=Paint("#59406e");pin.BorderBrush=Paint("#a875db");}
            else{pin!.ClearValue(BackgroundProperty);pin.ClearValue(BorderBrushProperty);}
        });
        Caption("M5,12 L19,12","최소화",()=>SystemCommands.MinimizeWindow(this));
        var max=Caption(maxGeometry,"최대화 / 복원",()=>{if(WindowState==WindowState.Maximized)SystemCommands.RestoreWindow(this);else SystemCommands.MaximizeWindow(this);});
        StateChanged+=(_,_)=>max.Content=Glyph(WindowState==WindowState.Maximized?restoreGeometry:maxGeometry);
        Caption("M6,6 L18,18 M18,6 L6,18","닫기",()=>SystemCommands.CloseWindow(this),true);
        var identity=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(11,0,0,0)};
        var mark=new Image{Source=AppTheme.AppIcon,Width=19,Height=19,Margin=new Thickness(0,0,8,0)};
        identity.Children.Add(mark);
        identity.Children.Add(new TextBlock{Text="NAS Speed Monitor",FontSize=13,FontWeight=FontWeights.SemiBold,Foreground=Paint("#f0edf5"),VerticalAlignment=VerticalAlignment.Center});
        identity.Children.Add(new TextBlock{Text="v"+SelfUpdate.Current.ToString(3),FontSize=11,Foreground=Paint("#c7b9d5"),Margin=new Thickness(8,0,0,0),VerticalAlignment=VerticalAlignment.Center});
        bar.Children.Add(identity);return bar;
    }
    static void StyleTargetCombo(ComboBox combo)
    {
        const string xaml="""
<Style xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="{x:Type ComboBox}">
 <Setter Property="Foreground" Value="#f0edf5"/>
 <Setter Property="Background" Value="#302e39"/>
 <Setter Property="BorderBrush" Value="#61586e"/>
 <Setter Property="Height" Value="32"/>
 <Setter Property="ItemContainerStyle">
  <Setter.Value>
   <Style TargetType="{x:Type ComboBoxItem}">
    <Setter Property="Foreground" Value="#f0edf5"/>
    <Setter Property="Padding" Value="9,6"/>
    <Setter Property="Template">
     <Setter.Value>
      <ControlTemplate TargetType="{x:Type ComboBoxItem}">
       <Border x:Name="item" Background="Transparent" Padding="{TemplateBinding Padding}"><ContentPresenter/></Border>
       <ControlTemplate.Triggers>
        <Trigger Property="IsHighlighted" Value="True"><Setter TargetName="item" Property="Background" Value="#59406e"/></Trigger>
        <Trigger Property="IsSelected" Value="True"><Setter TargetName="item" Property="Background" Value="#4d455a"/></Trigger>
       </ControlTemplate.Triggers>
      </ControlTemplate>
     </Setter.Value>
    </Setter>
   </Style>
  </Setter.Value>
 </Setter>
 <Setter Property="Template">
  <Setter.Value>
   <ControlTemplate TargetType="{x:Type ComboBox}">
    <Grid>
     <ToggleButton x:Name="toggle" Focusable="False" ClickMode="Press" IsChecked="{Binding IsDropDownOpen, RelativeSource={RelativeSource TemplatedParent}, Mode=TwoWay}">
      <ToggleButton.Template>
       <ControlTemplate TargetType="{x:Type ToggleButton}">
        <Border x:Name="field" Background="#302e39" BorderBrush="#61586e" BorderThickness="1" CornerRadius="5">
         <Path Data="M0,0 L4,4 8,0" Stroke="#c7b9d5" StrokeThickness="1.5" HorizontalAlignment="Right" VerticalAlignment="Center" Margin="0,0,10,0"/>
        </Border>
        <ControlTemplate.Triggers>
         <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="field" Property="BorderBrush" Value="#a875db"/></Trigger>
         <Trigger Property="IsEnabled" Value="False"><Setter TargetName="field" Property="Opacity" Value="0.6"/></Trigger>
        </ControlTemplate.Triggers>
       </ControlTemplate>
      </ToggleButton.Template>
     </ToggleButton>
     <ContentPresenter Content="{TemplateBinding SelectionBoxItem}" ContentTemplate="{TemplateBinding SelectionBoxItemTemplate}" ContentTemplateSelector="{TemplateBinding ItemTemplateSelector}" IsHitTestVisible="False" VerticalAlignment="Center" Margin="9,0,28,0" TextElement.Foreground="#f0edf5"/>
     <Popup x:Name="PART_Popup" Placement="Bottom" IsOpen="{TemplateBinding IsDropDownOpen}" AllowsTransparency="True" Focusable="False" PopupAnimation="Fade">
      <Border Background="#302e39" BorderBrush="#776587" BorderThickness="1" CornerRadius="5" MinWidth="{Binding ActualWidth, RelativeSource={RelativeSource TemplatedParent}}" MaxHeight="260">
       <ScrollViewer CanContentScroll="True" VerticalScrollBarVisibility="Auto"><ItemsPresenter/></ScrollViewer>
      </Border>
     </Popup>
    </Grid>
   </ControlTemplate>
  </Setter.Value>
 </Setter>
</Style>
""";
        combo.Style=(Style)XamlReader.Parse(xaml);
    }
    sealed record LocalAddress(string Adapter,string Address,string Family);
    void ShowLocalAddresses(Window? owner=null)
    {
        try
        {
            var rows=new List<LocalAddress>();
            foreach(var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if(nic.OperationalStatus!=OperationalStatus.Up||nic.NetworkInterfaceType==NetworkInterfaceType.Loopback)continue;
                foreach(var ip in nic.GetIPProperties().UnicastAddresses)
                {
                    if(IPAddress.IsLoopback(ip.Address))continue;
                    var family=ip.Address.AddressFamily;
                    if(family!=AddressFamily.InterNetwork&&family!=AddressFamily.InterNetworkV6)continue;
                    rows.Add(new LocalAddress(nic.Name,ip.Address.ToString(),family==AddressFamily.InterNetwork?"IPv4":"IPv6"));
                }
            }
            rows=rows.OrderBy(x=>x.Family).ThenBy(x=>x.Adapter).ThenBy(x=>x.Address).ToList();
            var dialog=OptionDialog("현재 컴퓨터 IP",owner??this,590,390);
            var root=new DockPanel{Margin=new Thickness(16)};
            var heading=new TextBlock{Text=$"컴퓨터 이름: {Environment.MachineName}\n활성 네트워크 어댑터의 로컬 IP 주소",Foreground=Muted,Margin=new Thickness(0,0,0,10),TextWrapping=TextWrapping.Wrap};
            DockPanel.SetDock(heading,Dock.Top);root.Children.Add(heading);
            var bottom=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
            DockPanel.SetDock(bottom,Dock.Bottom);root.Children.Add(bottom);
            var cards=new StackPanel();
            foreach(var item in rows)
            {
                var line=new DockPanel{LastChildFill=true};
                var copy=Button("복사",()=>{
                    try{Clipboard.SetText(item.Address);heading.Text=$"컴퓨터 이름: {Environment.MachineName}\n{item.Address} 복사 완료";}
                    catch(Exception ex){heading.Text="복사 실패: "+ex.Message;}
                });
                DockPanel.SetDock(copy,Dock.Right);line.Children.Add(copy);
                var identity=new StackPanel{VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(8,3,6,3)};
                identity.Children.Add(new TextBlock{Text=$"{item.Adapter}  ·  {item.Family}",Foreground=Muted,FontSize=12,TextWrapping=TextWrapping.Wrap});
                identity.Children.Add(new TextBlock{Text=item.Address,Foreground=Brushes.White,FontSize=16,FontWeight=FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap});
                line.Children.Add(identity);
                cards.Children.Add(new Border{Background=FieldBg,BorderBrush=FieldEdge,BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(6),Padding=new Thickness(5),Margin=new Thickness(0,0,0,6),Child=line});
            }
            bottom.Children.Add(Button("닫기",dialog.Close));
            if(rows.Count==0)cards.Children.Add(new TextBlock{Text="활성 IP 주소가 없습니다.",Foreground=Muted});
            root.Children.Add(new ScrollViewer{Content=cards,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
            SetOptionContent(dialog,"현재 컴퓨터 IP",root);dialog.ShowDialog();

        }
        catch(Exception ex){MessageBox.Show(this,"IP 확인 실패: "+ex.Message);}
    }
    static Border Wrap(UIElement child)=>new(){Background=Panel,CornerRadius=new CornerRadius(10),Margin=new Thickness(3),Padding=new Thickness(8),Child=child};
    static void StyleInput(TextBox t){t.Padding=new Thickness(8,5,8,5);t.Height=32;t.Background=FieldBg;t.Foreground=Brushes.White;t.BorderBrush=FieldEdge;t.CaretBrush=Brushes.White;t.Margin=new Thickness(0,3,6,3);}
    static void Field(Grid g,int col,string label,TextBox t){var s=new StackPanel();s.Children.Add(new TextBlock{Text=label,Foreground=Paint("#c7b9d5"),FontSize=12});StyleInput(t);s.Children.Add(t);Grid.SetColumn(s,col);g.Children.Add(s);}
    internal static void StyleButton(Button b,bool danger=false,bool caption=false,bool captionClose=false)
    {
        static Brush ColorBrush(byte r,byte g,byte b)=>new SolidColorBrush(Color.FromRgb(r,g,b));
        var style=new Style(typeof(Button));
        style.Setters.Add(new Setter(BackgroundProperty,caption?Brushes.Transparent:danger?ColorBrush(145,49,55):Paint("#4d455a")));
        style.Setters.Add(new Setter(ForegroundProperty,Brushes.White));
        style.Setters.Add(new Setter(BorderBrushProperty,caption?Paint("#80776587"):danger?ColorBrush(205,101,105):FieldEdge));
        style.Setters.Add(new Setter(BorderThicknessProperty,new Thickness(1)));
        style.Setters.Add(new Setter(PaddingProperty,new Thickness(10,6,10,6)));
        style.Setters.Add(new Setter(HorizontalContentAlignmentProperty,HorizontalAlignment.Center));
        style.Setters.Add(new Setter(VerticalContentAlignmentProperty,VerticalAlignment.Center));
        var border=new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.BackgroundProperty,new TemplateBindingExtension(BackgroundProperty));
        border.SetValue(Border.BorderBrushProperty,new TemplateBindingExtension(BorderBrushProperty));
        border.SetValue(Border.BorderThicknessProperty,new TemplateBindingExtension(BorderThicknessProperty));
        border.SetValue(Border.CornerRadiusProperty,new CornerRadius(5));
        border.SetValue(Border.PaddingProperty,new TemplateBindingExtension(PaddingProperty));
        var presenter=new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(ContentPresenter.ContentProperty,new TemplateBindingExtension(ContentControl.ContentProperty));
        presenter.SetValue(ContentPresenter.ContentTemplateProperty,new TemplateBindingExtension(ContentControl.ContentTemplateProperty));
        presenter.SetValue(HorizontalAlignmentProperty,new TemplateBindingExtension(HorizontalContentAlignmentProperty));
        presenter.SetValue(VerticalAlignmentProperty,new TemplateBindingExtension(VerticalContentAlignmentProperty));
        presenter.SetValue(System.Windows.Documents.TextElement.ForegroundProperty,new TemplateBindingExtension(ForegroundProperty));
        presenter.SetValue(ContentPresenter.RecognizesAccessKeyProperty,true);
        border.AppendChild(presenter);
        style.Setters.Add(new Setter(TemplateProperty,new ControlTemplate(typeof(Button)){VisualTree=border}));
        void State(DependencyProperty property,Brush background,Brush foreground,Brush outline)
        {
            var trigger=new Trigger{Property=property,Value=property!=IsEnabledProperty};
            trigger.Setters.Add(new Setter(BackgroundProperty,background));
            trigger.Setters.Add(new Setter(ForegroundProperty,foreground));
            trigger.Setters.Add(new Setter(BorderBrushProperty,outline));
            style.Triggers.Add(trigger);
        }
        State(IsMouseOverProperty,captionClose?Paint("#63323e"):danger?ColorBrush(177,65,70):caption?Paint("#50776587"):Paint("#604d76"),Brushes.White,captionClose?Paint("#d2788a"):Paint("#a875db"));
        State(System.Windows.Controls.Primitives.ButtonBase.IsPressedProperty,danger?ColorBrush(113,37,42):Paint("#67458d"),Brushes.White,Paint("#a875db"));
        var focus=new Trigger{Property=IsKeyboardFocusedProperty,Value=true};
        focus.Setters.Add(new Setter(BorderBrushProperty,Blue));style.Triggers.Add(focus);
        State(IsEnabledProperty,Paint("#32303a"),Paint("#91899b"),Paint("#4d4656"));
        b.Margin=new Thickness(3,6,3,3);b.Style=style;
    }
    static Button Button(string text,Action action){var b=new Button{Content=text};StyleButton(b);b.Click+=(_,_)=>action();return b;}
    bool Save()
    {
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(SettingsPath)!);
            var selected=(targets.SelectedItem as TargetProfile)?.Name??"";
            File.WriteAllText(SettingsPath,JsonSerializer.Serialize(new Settings(host.Text,port.Text,seconds.Text,"",profiles,selected,useMbps?"Mbps":"Gbps",serverPort,serverAutoStart,clientAdapterId,serverAdapterIds)));
            return true;
        }
        catch(Exception ex){status.Text="설정 저장 실패: "+ex.Message;return false;}
    }
    void RefreshProfiles(TargetProfile? selected)
    {
        refreshingProfiles=true;
        try{targets.ItemsSource=null;targets.ItemsSource=profiles.ToArray();targets.SelectedItem=selected;}
        finally{refreshingProfiles=false;}
    }
    void LoadProfile(TargetProfile item)
    {
        targetName.Text=item.Name;host.Text=item.Host;port.Text=item.Port;
        addressHint.Text=$"대상 주소: {item.Host}:{item.Port}";
    }
    void ClearTarget()
    {
        targetName.Clear();host.Clear();port.Text="5201";
        addressHint.Text="등록된 장치가 없습니다. 타이틀바의 옵션에서 상대 장치를 추가하세요.";
    }
    Window OptionDialog(string title,Window owner,double width,double height)
    {
        var w=new Window{Owner=owner,Title=title,Width=width,Height=height,MinWidth=width,MinHeight=height,WindowStartupLocation=WindowStartupLocation.CenterOwner,ShowInTaskbar=false};
        AppTheme.ConfigureDialog(w);return w;
    }
    void SetOptionContent(Window w,string title,UIElement content)=>AppTheme.SetDialogContent(w,title,content);
    void ShowOptions()
    {
        if(active!=null||updating||preparingEngine||optionsOpen){status.Text="측정 또는 업데이트 중에는 옵션을 열 수 없습니다.";return;}
        optionsOpen=true;
        try
        {
            var w=OptionDialog("옵션",this,650,530);
            var layout=new DockPanel{Margin=new Thickness(14)};
            var tabs=new UniformGridCompat(3);DockPanel.SetDock(tabs,Dock.Top);layout.Children.Add(tabs);
            var body=new ContentControl{Margin=new Thickness(0,12,0,0)};layout.Children.Add(body);
            var dev=Button("클라이언트 모드",()=>{});var local=Button("내 컴퓨터 정보",()=>{});var server=Button("서버 모드",()=>{});
            tabs.Children.Add(dev);tabs.Children.Add(server);tabs.Children.Add(local);
            void Select(Button current)
            {
                foreach(var x in new[]{dev,local,server}){x.ClearValue(BackgroundProperty);x.ClearValue(BorderBrushProperty);}
                current.Background=Paint("#59406e");current.BorderBrush=Paint("#a875db");
            }
            void DevicePage()
            {
                Select(dev);
                var panel=new DockPanel();
                var adapterRow=new DockPanel{Margin=new Thickness(0,0,0,8)};
                var choose=Button("네트워크 카드 선택",()=>{
                    var choice=ChooseAdapters(w,false,new[]{clientAdapterId});
                    if(choice==null)return;
                    var old=clientAdapterId;clientAdapterId=choice.FirstOrDefault()??"";
                    if(!Save())clientAdapterId=old;
                    DevicePage();
                });
                DockPanel.SetDock(choose,Dock.Right);adapterRow.Children.Add(choose);
                adapterRow.Children.Add(new TextBlock{Text="측정 카드: "+NetworkCards.Summary(new[]{clientAdapterId}),Foreground=Muted,TextWrapping=TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Center});
                DockPanel.SetDock(adapterRow,Dock.Top);panel.Children.Add(adapterRow);
                var header=new DockPanel{Margin=new Thickness(0,0,0,8)};
                var actionsTop=new StackPanel{Orientation=Orientation.Horizontal};DockPanel.SetDock(actionsTop,Dock.Right);header.Children.Add(actionsTop);
                actionsTop.Children.Add(Button("서버 검색",()=>{if(SearchServers(w))DevicePage();}));
                actionsTop.Children.Add(Button("＋ 수동 등록",()=>{if(EditDevice(w,null))DevicePage();}));
                header.Children.Add(new TextBlock{Text="등록된 서버",FontSize=17,FontWeight=FontWeights.SemiBold,VerticalAlignment=VerticalAlignment.Center});
                DockPanel.SetDock(header,Dock.Top);panel.Children.Add(header);
                var list=new StackPanel();
                foreach(var item in profiles.ToArray())
                {
                    var row=new DockPanel{LastChildFill=true};
                    var actions=new StackPanel{Orientation=Orientation.Horizontal};DockPanel.SetDock(actions,Dock.Right);row.Children.Add(actions);
                    actions.Children.Add(Button("수정",()=>{if(EditDevice(w,item))DevicePage();}));
                    actions.Children.Add(Button("삭제",()=>{
                        if(MessageBox.Show(w,$"'{item.Name}' 장치를 삭제할까요?","장치 삭제",MessageBoxButton.YesNo,MessageBoxImage.Question)==MessageBoxResult.Yes)
                        {
                            var next=profiles.Where(x=>x!=item).ToList();
                            var selected=targets.SelectedItem as TargetProfile;
                            if(CommitProfiles(w,next,selected==item?next.FirstOrDefault():selected))DevicePage();
                        }
                    }));
                    var identity=new StackPanel{VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(6,0,0,0)};
                    identity.Children.Add(new TextBlock{Text=item.Name,FontWeight=FontWeights.SemiBold,TextTrimming=TextTrimming.CharacterEllipsis});
                    identity.Children.Add(new TextBlock{Text=$"{item.Host}:{item.Port}",Foreground=Muted,FontSize=12,TextTrimming=TextTrimming.CharacterEllipsis});
                    row.Children.Add(identity);
                    list.Children.Add(new Border{Background=FieldBg,BorderBrush=FieldEdge,BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(6),Margin=new Thickness(0,0,0,6),Padding=new Thickness(6,3,6,3),Child=row});
                }
                if(profiles.Count==0)list.Children.Add(new TextBlock{Text="등록된 서버가 없습니다.",Foreground=Muted,Margin=new Thickness(8)});
                panel.Children.Add(new ScrollViewer{Content=list,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
                body.Content=panel;
            }
            void LocalPage()
            {
                Select(local);var panel=new StackPanel{Margin=new Thickness(10)};
                panel.Children.Add(new TextBlock{Text="현재 컴퓨터 정보",FontSize=19,FontWeight=FontWeights.SemiBold});
                panel.Children.Add(new TextBlock{Text=Environment.MachineName,Foreground=Muted,Margin=new Thickness(0,8,0,8)});
                panel.Children.Add(Button("내 IP 주소 확인 및 복사",()=>ShowLocalAddresses(w)));body.Content=panel;
            }
            Action? detachServer=null;
            void ServerPage()
            {
                Select(server);detachServer?.Invoke();
                var panel=new DockPanel();
                var bottom=new StackPanel();
                var auto=new CheckBox{Content="프로그램 시작 시 서버 자동 실행",IsChecked=serverAutoStart,Foreground=Brushes.White,Margin=new Thickness(4,8,0,4)};
                bool restoring=false;
                auto.Checked+=(_,_)=>{if(restoring)return;var previous=serverAutoStart;serverAutoStart=true;if(!Save()){serverAutoStart=previous;restoring=true;auto.IsChecked=previous;restoring=false;}};
                auto.Unchecked+=(_,_)=>{if(restoring)return;var previous=serverAutoStart;serverAutoStart=false;if(!Save()){serverAutoStart=previous;restoring=true;auto.IsChecked=previous;restoring=false;}};
                bottom.Children.Add(auto);
                var actionRow=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
                var start=Button("서버 시작",()=>{});var stopServer=Button("서버 중지",listener.Stop);StyleButton(stopServer,true);
                actionRow.Children.Add(start);actionRow.Children.Add(stopServer);bottom.Children.Add(actionRow);
                DockPanel.SetDock(bottom,Dock.Bottom);panel.Children.Add(bottom);
                var fields=new StackPanel();
                var state=new TextBlock{FontSize=16,FontWeight=FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,8)};fields.Children.Add(state);
                fields.Children.Add(new TextBlock{Text="컴퓨터 이름: "+Environment.MachineName,Foreground=Muted,Margin=new Thickness(0,0,0,8)});
                var portRow=new DockPanel();var portBox=new TextBox{Text=serverPort,Width=100};StyleInput(portBox);
                DockPanel.SetDock(portBox,Dock.Right);portRow.Children.Add(portBox);portRow.Children.Add(new TextBlock{Text="서버 포트",VerticalAlignment=VerticalAlignment.Center});fields.Children.Add(portRow);
                var chooseCards=Button("서버 네트워크 카드 선택",()=>{
                    var choice=ChooseAdapters(w,true,serverAdapterIds);
                    if(choice==null)return;
                    var old=serverAdapterIds;serverAdapterIds=choice;
                    if(!Save())serverAdapterIds=old;
                    ServerPage();
                });fields.Children.Add(chooseCards);
                fields.Children.Add(new TextBlock{Text="대기 카드: "+NetworkCards.Summary(serverAdapterIds),Foreground=Muted,TextWrapping=TextWrapping.Wrap});
                fields.Children.Add(new TextBlock{Text="클라이언트 접속 주소",Foreground=Muted,Margin=new Thickness(0,8,0,4)});
                var addresses=new StackPanel();fields.Children.Add(addresses);
                void RenderAddresses()
                {
                    addresses.Children.Clear();
                    foreach(var address in NetworkDiscovery.LocalAddresses().Where(x=>listener.Running?listener.AllInterfaces||listener.ListeningAddresses.Contains(x.Address.ToString()):serverAdapterIds.Count==0||NetworkCards.SelectedAddresses(serverAdapterIds).Any(a=>a.Equals(x.Address))))
                    {
                        string endpoint=address.Address.AddressFamily==AddressFamily.InterNetworkV6?$"[{address.Address}]:{portBox.Text}":$"{address.Address}:{portBox.Text}";
                        var line=new DockPanel();var copy=Button("전체 복사",()=>{try{Clipboard.SetText(endpoint);}catch(Exception ex){MessageBox.Show(w,ex.Message);}});
                        DockPanel.SetDock(copy,Dock.Right);line.Children.Add(copy);
                        var identity=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
                        identity.Children.Add(new TextBlock{Text=NetworkCards.LabelForAddress(address.Address)+" · "+(address.Address.AddressFamily==AddressFamily.InterNetwork?"IPv4":"IPv6"),Foreground=Muted,FontSize=12,TextWrapping=TextWrapping.Wrap});
                        identity.Children.Add(new TextBlock{Text=endpoint,FontSize=16,FontWeight=FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap});
                        line.Children.Add(identity);addresses.Children.Add(new Border{Background=FieldBg,BorderBrush=FieldEdge,BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(6),Padding=new Thickness(8,3,8,3),Margin=new Thickness(0,0,0,5),Child=line});
                    }
                    if(addresses.Children.Count==0)addresses.Children.Add(new TextBlock{Text="사용 가능한 네트워크 주소가 없습니다.",Foreground=Muted});
                }
                void Refresh()
                {
                    state.Text=listener.Status;state.Foreground=listener.Listening?Green:Muted;
                    start.IsEnabled=!listener.Running;stopServer.IsEnabled=listener.Running;portBox.IsEnabled=!listener.Running;chooseCards.IsEnabled=!listener.Running;
                    RenderAddresses();
                    if(listener.Running&&listener.Port>0&&portBox.Text!=listener.Port.ToString())portBox.Text=listener.Port.ToString();
                }
                void SavePort()
                {
                    if(listener.Running)return;
                    if(int.TryParse(portBox.Text,out int pn)&&pn>=1&&pn<=65535)
                    {
                        var before=serverPort;serverPort=pn.ToString(CultureInfo.InvariantCulture);
                        if(!Save()){serverPort=before;portBox.Text=before;}
                    }
                    else portBox.Text=serverPort;
                }
                portBox.TextChanged+=(_,_)=>RenderAddresses();
                portBox.LostKeyboardFocus+=(_,_)=>SavePort();
                start.Click+=async (_,_)=>{
                    if(!int.TryParse(portBox.Text,out int pn)||pn<1||pn>65535){MessageBox.Show(w,"포트는 1~65535 사이로 입력하세요.");return;}
                    var before=serverPort;serverPort=pn.ToString(CultureInfo.InvariantCulture);
                    if(!Save()){serverPort=before;return;}
                    await listener.StartAsync(pn,serverAdapterIds.ToArray());
                };
                listener.Changed+=Refresh;detachServer=()=>{listener.Changed-=Refresh;detachServer=null;};
                fields.Children.Add(Button("IP 주소 새로 확인",RenderAddresses));
                fields.Children.Add(new TextBlock{Text="옵션을 닫아도 서버 대기는 유지됩니다. 서버와 클라이언트는 독립적으로 작동합니다. 신뢰하는 내부 네트워크에서만 사용하세요.",Foreground=Muted,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,0)});
                panel.Children.Add(new ScrollViewer{Content=fields,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
                body.Content=panel;RenderAddresses();Refresh();
            }
            dev.Click+=(_,_)=>{detachServer?.Invoke();DevicePage();};local.Click+=(_,_)=>{detachServer?.Invoke();LocalPage();};server.Click+=(_,_)=>ServerPage();
            w.Closed+=(_,_)=>detachServer?.Invoke();
            DevicePage();SetOptionContent(w,"옵션",layout);w.ShowDialog();
        }
        finally{optionsOpen=false;}
    }
    List<string>? ChooseAdapters(Window owner,bool multi,IEnumerable<string> selected)
    {
        var w=OptionDialog(multi?"서버 네트워크 카드":"클라이언트 네트워크 카드",owner,650,520);
        var root=new DockPanel{Margin=new Thickness(14)};
        var current=selected.Where(x=>!string.IsNullOrEmpty(x)).ToHashSet();
        var auto=current.Count==0;
        var heading=new TextBlock{Text=multi?"서버 대기를 허용할 카드를 선택하세요.":"속도 측정 및 서버 검색에 사용할 카드를 선택하세요.",Foreground=Muted,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,8)};
        DockPanel.SetDock(heading,Dock.Top);root.Children.Add(heading);
        var buttons=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
        var save=Button("적용",()=>{});buttons.Children.Add(Button("취소",w.Close));buttons.Children.Add(save);
        DockPanel.SetDock(buttons,Dock.Bottom);root.Children.Add(buttons);
        var list=new StackPanel();root.Children.Add(new ScrollViewer{Content=list,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        var timer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromSeconds(2)};
        string previous="";
        List<string>? result=null;
        void Render(bool force=false)
        {
            var cards=NetworkCards.Read();
            var signature=string.Join("|",cards.Select(x=>x.Id+x.Speed+x.Connected+string.Join(",",x.Addresses.Select(a=>a.ToString()))));
            if(!force&&signature==previous)return;
            previous=signature;list.Children.Clear();
            var automatic=new RadioButton{Content=multi?"모든 네트워크 카드 (자동)":"자동 선택 (Windows 기본)",IsChecked=auto,Foreground=Brushes.White,Margin=new Thickness(8),GroupName="adapterAuto"};
            automatic.Click+=(_,_)=>{auto=true;current.Clear();Render(true);};list.Children.Add(automatic);
            foreach(var card in cards)
            {
                var row=new DockPanel();
                var choice=new CheckBox{IsChecked=!auto&&current.Contains(card.Id),IsEnabled=card.Usable,Margin=new Thickness(4,4,10,4),VerticalAlignment=VerticalAlignment.Center};
                choice.Click+=(_,_)=>{
                    auto=false;
                    if(choice.IsChecked==true){if(!multi)current.Clear();current.Add(card.Id);}
                    else current.Remove(card.Id);
                    if(current.Count==0)auto=true;Render(true);
                };
                DockPanel.SetDock(choice,Dock.Left);row.Children.Add(choice);
                var speed=new TextBlock{Text=card.SpeedText,Foreground=card.Connected?Green:Muted,FontWeight=FontWeights.SemiBold,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(8,0,0,0)};
                DockPanel.SetDock(speed,Dock.Right);row.Children.Add(speed);
                var identity=new StackPanel();
                identity.Children.Add(new TextBlock{Text=card.Name,FontWeight=FontWeights.SemiBold});
                identity.Children.Add(new TextBlock{Text=card.Model,Foreground=Muted,FontSize=12,TextWrapping=TextWrapping.Wrap});
                identity.Children.Add(new TextBlock{Text=card.Addresses.Count==0?(card.Connected?"IP 주소 없음":"연결 끊김"):string.Join(" · ",card.Addresses),Foreground=Muted,FontSize=12,TextWrapping=TextWrapping.Wrap});
                row.Children.Add(identity);
                list.Children.Add(new Border{Background=current.Contains(card.Id)?Paint("#40364e"):FieldBg,BorderBrush=current.Contains(card.Id)?Paint("#a875db"):FieldEdge,BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(6),Padding=new Thickness(8),Margin=new Thickness(0,0,0,6),Child=row});
            }
            foreach(var missing in current.Where(id=>!cards.Any(c=>c.Id==id)))
                list.Children.Add(new TextBlock{Text="이전에 선택한 카드가 없습니다: "+missing,Foreground=Muted,TextWrapping=TextWrapping.Wrap});
            save.IsEnabled=auto||(current.Count>0&&current.All(id=>cards.Any(c=>c.Id==id&&c.Usable)));
        }
        save.Click+=(_,_)=>{result=auto?new():current.ToList();w.DialogResult=true;};
        timer.Tick+=(_,_)=>Render();w.Closed+=(_,_)=>timer.Stop();
        Render(true);SetOptionContent(w,w.Title,root);timer.Start();w.ShowDialog();return result;
    }
    bool EditDevice(Window owner,TargetProfile? item,TargetProfile? suggestion=null)
    {
        var w=OptionDialog(item==null?"서버 등록":"서버 수정",owner,470,300);
        var panel=new StackPanel{Margin=new Thickness(18)};
        var name=new TextBox{Text=item?.Name??suggestion?.Name??""};var ip=new TextBox{Text=item?.Host??suggestion?.Host??""};var pbox=new TextBox{Text=item?.Port??suggestion?.Port??"5201"};
        foreach(var entry in new[]{("서버 이름",name),("IP / 호스트 주소",ip),("포트",pbox)})
        {panel.Children.Add(new TextBlock{Text=entry.Item1,Foreground=Muted,FontSize=12});StyleInput(entry.Item2);panel.Children.Add(entry.Item2);}
        var row=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
        row.Children.Add(Button("취소",()=>w.DialogResult=false));
        row.Children.Add(Button(item==null?"추가":"저장",()=>{
            var n=name.Text.Trim();var h=ip.Text.Trim();
            if(n.Length==0||h.Length==0||h.StartsWith('-')||h.Any(char.IsWhiteSpace)||!int.TryParse(pbox.Text,out var pn)||pn<1||pn>65535)
            {MessageBox.Show(w,"장치 이름, 주소, 포트(1~65535)를 확인하세요.");return;}
            if(profiles.Any(x=>x!=item&&string.Equals(x.Name,n,StringComparison.OrdinalIgnoreCase)))
            {MessageBox.Show(w,"같은 이름의 장치가 이미 등록되어 있습니다.");return;}
            if(profiles.Any(x=>x!=item&&string.Equals(x.Host,h,StringComparison.OrdinalIgnoreCase)&&int.TryParse(x.Port,out int existing)&&existing==pn))
            {MessageBox.Show(w,"같은 주소와 포트가 이미 등록되어 있습니다.");return;}
            var replacement=new TargetProfile(n,h,pn.ToString(CultureInfo.InvariantCulture));
            var next=profiles.ToList();
            if(item==null)next.Add(replacement);else next[next.IndexOf(item)]=replacement;
            var selected=targets.SelectedItem as TargetProfile;
            if(CommitProfiles(w,next,item==null||selected==item?replacement:selected))w.DialogResult=true;
        }));
        panel.Children.Add(row);SetOptionContent(w,w.Title,panel);return w.ShowDialog()==true;
    }
    bool CommitProfiles(Window owner,List<TargetProfile> next,TargetProfile? selected)
    {
        var before=profiles.ToArray();var oldSelected=targets.SelectedItem as TargetProfile;
        profiles.Clear();profiles.AddRange(next);RefreshProfiles(selected);
        if(selected!=null)LoadProfile(selected);else ClearTarget();
        if(Save()){status.Text="장치 목록 저장 완료";return true;}
        profiles.Clear();profiles.AddRange(before);RefreshProfiles(oldSelected);
        if(oldSelected!=null)LoadProfile(oldSelected);else ClearTarget();
        MessageBox.Show(owner,"장치 목록을 저장하지 못했습니다. 변경 전 상태로 되돌렸습니다.");
        return false;
    }
    static void Open(string url)=>Process.Start(new ProcessStartInfo(url){UseShellExecute=true});
    bool updating;
    async Task CheckUpdate(bool manual)
    {
        if(updating||active!=null||preparingEngine||optionsOpen){if(manual)MessageBox.Show("측정, 대기 또는 업데이트 중입니다.");return;}
        updating=true;
        profileRow.IsEnabled=false;
        foreach(var b in starts)b.IsEnabled=false;
        try
        {
            var release=await SelfUpdate.Find();
            if(release==null){if(manual)MessageBox.Show("현재 버전이 최신입니다.");return;}
            var result=UpdateWindow.ConfirmDownload(this,release,Save);
            if(result==true)
            {
                status.Text="다운로드 및 검증 완료 · 설치 프로그램 시작";
                Application.Current.Shutdown();
            }
        }
        catch(Exception ex){status.Text="업데이트 실패: "+ex.Message;if(manual)MessageBox.Show(status.Text);}
        finally{updating=false;profileRow.IsEnabled=true;foreach(var b in starts)b.IsEnabled=true;}
    }
    async Task InitializeEngine()
    {
        preparingEngine=true;
        foreach(var b in starts)b.IsEnabled=false;
        status.Text="iPerf3 측정 엔진 준비 중…";
        try
        {
            await EngineProvisioner.PrepareAsync();
            status.Text="측정 준비 완료 · 상대 장치를 선택하세요.";
        }
        catch(Exception ex){status.Text="엔진 준비 실패: "+ex.Message+" · 측정 버튼을 누르면 다시 시도합니다.";}
        finally{preparingEngine=false;foreach(var b in starts)b.IsEnabled=true;}
    }
    bool SearchServers(Window owner)
    {
        var w=OptionDialog("iPerf3 서버 검색",owner,620,460);
        var root=new DockPanel{Margin=new Thickness(14)};
        var header=new StackPanel();
        header.Children.Add(new TextBlock{Text="검색 카드: "+NetworkCards.Summary(new[]{clientAdapterId})+" · 사설 IPv4 최대 /24",Foreground=Muted,TextWrapping=TextWrapping.Wrap});
        var row=new StackPanel{Orientation=Orientation.Horizontal};
        var pbox=new TextBox{Text="5201",Width=100};StyleInput(pbox);
        row.Children.Add(new TextBlock{Text="검색 포트",VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,8,0)});
        row.Children.Add(pbox);
        var start=Button("검색 시작",()=>{});var cancel=Button("검색 중지",()=>{});cancel.IsEnabled=false;
        row.Children.Add(start);row.Children.Add(cancel);header.Children.Add(row);
        var info=new TextBlock{Foreground=Muted,Text="검색할 포트를 확인한 후 시작하세요.",Margin=new Thickness(0,4,0,8),TextWrapping=TextWrapping.Wrap};header.Children.Add(info);
        DockPanel.SetDock(header,Dock.Top);root.Children.Add(header);
        var results=new StackPanel();root.Children.Add(new ScrollViewer{Content=results,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        bool changed=false,closed=false;CancellationTokenSource? scan=null;
        w.Closed+=(_,_)=>{closed=true;scan?.Cancel();};
        cancel.Click+=(_,_)=>scan?.Cancel();
        start.Click+=async (_,_)=>{
            if(scan!=null)return;
            if(!int.TryParse(pbox.Text,out int pn)||pn<1||pn>65535){info.Text="포트는 1~65535 사이로 입력하세요.";return;}
            using var cts=new CancellationTokenSource();scan=cts;
            start.IsEnabled=pbox.IsEnabled=false;cancel.IsEnabled=true;results.Children.Clear();
            int found=0,done=0;
            var progress=new Progress<(int Done,int Total,IPAddress? Found)>(r=>{
                if(closed||scan!=cts||cts.IsCancellationRequested)return;
                done=Math.Max(done,r.Done);
                if(r.Found!=null)
                {
                    found++;
                    string address=r.Found.ToString(),portText=pn.ToString(CultureInfo.InvariantCulture);
                    var line=new DockPanel();
                    bool exists=profiles.Any(x=>string.Equals(x.Host,address,StringComparison.OrdinalIgnoreCase)&&x.Port==portText);
                    var add=Button(exists?"등록됨":"저장",()=>{});add.IsEnabled=!exists;
                    add.Click+=(_,_)=>{if(EditDevice(w,null,new TargetProfile(address,address,portText))){changed=true;add.Content="등록됨";add.IsEnabled=false;}};
                    DockPanel.SetDock(add,Dock.Right);line.Children.Add(add);
                    var identity=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
                    identity.Children.Add(new TextBlock{Text=$"{address}:{portText}",FontWeight=FontWeights.SemiBold});
                    identity.Children.Add(new TextBlock{Text="iPerf3 연결 시험 성공",Foreground=Green,FontSize=12});line.Children.Add(identity);
                    results.Children.Add(new Border{Background=FieldBg,BorderBrush=FieldEdge,BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(6),Padding=new Thickness(8),Margin=new Thickness(0,0,0,6),Child=line});
                }
                info.Text=$"검색 중 {done}/{r.Total} · 발견 {found}개";
            });
            try
            {
                info.Text="측정 엔진 준비 중…";
                var exe=await EngineProvisioner.PrepareAsync(cts.Token);
                var count=await NetworkDiscovery.ScanAsync(exe,pn,progress,cts.Token,clientAdapterId);
                await Dispatcher.InvokeAsync(()=>{},System.Windows.Threading.DispatcherPriority.Background);
                if(!closed)info.Text=$"검색 완료 · {count}개 확인. 사용 중이거나 방화벽으로 차단된 서버는 검색되지 않을 수 있습니다.";
            }
            catch(OperationCanceledException){if(!closed)info.Text="검색 중지됨";}
            catch(Exception ex){if(!closed)info.Text="검색 실패: "+ex.Message;}
            finally{scan=null;if(!closed){start.IsEnabled=pbox.IsEnabled=true;cancel.IsEnabled=false;}}
        };
        SetOptionContent(w,"iPerf3 서버 검색",root);w.ShowDialog();return changed;
    }
    async Task Run(string mode)
    {
        if(active!=null||updating||preparingEngine||optionsOpen)return;
        if(targets.SelectedItem is not TargetProfile chosen){status.Text="옵션에서 상대 장치를 등록하고 선택하세요.";return;}
        LoadProfile(chosen);
        var h=host.Text.Trim();
        if(h.Length==0||h.StartsWith('-')||h.Any(char.IsWhiteSpace)||!int.TryParse(port.Text,out int p)||p<1||p>65535||!int.TryParse(seconds.Text,out int t)||t<1||t>300)
        {status.Text="NAS 주소, 포트(1~65535), 측정 시간(1~300초)을 확인하세요.";return;}
        Save();using var cts=new CancellationTokenSource();active=cts;
        foreach(var b in starts)b.IsEnabled=false;stop.IsEnabled=true;host.IsEnabled=port.IsEnabled=seconds.IsEnabled=profileRow.IsEnabled=false;
        upSamples.Clear();downSamples.Clear();up.Reset();down.Reset();plot.Clear();summary.Text="";
        try
        {
            status.Text="측정 엔진 확인 중…";
            var exe=await EngineProvisioner.PrepareAsync(cts.Token);
            var binding=await NetworkCards.ResolveClientAsync(clientAdapterId,h,cts.Token);
            foreach(var phase in mode=="both"?new[]{"up","down"}:new[]{mode})
            {
                status.Text=phase=="up"?"업로드 측정 중…":phase=="down"?"다운로드 측정 중…":"양방향 동시 측정 중…";
                await Measure(exe,h,p,t,phase,cts.Token,binding);
            }
            summary.Text=string.Join("   |   ",new[]{Result("업로드",upSamples),Result("다운로드",downSamples)}.Where(s=>s.Length>0));
            status.Text="측정 완료 · 계기판은 구간 가중 평균";
        }
        catch(OperationCanceledException){status.Text="측정 중단 또는 시간 초과 · 부분 결과"; }
        catch(Exception ex){status.Text="측정 실패: "+ex.Message;}
        finally{active=null;foreach(var b in starts)b.IsEnabled=true;stop.IsEnabled=false;host.IsEnabled=port.IsEnabled=seconds.IsEnabled=profileRow.IsEnabled=true;}
    }
    static double Average(List<(double Time,double Rate)> s)=>s.Sum(x=>x.Time*x.Rate)/s.Sum(x=>x.Time);
    static string Unit(bool mbps)=>mbps?"Mbps":"Gbps";
    static string RateText(double gbps,bool mbps)=>mbps?(gbps*1000).ToString("F1"):gbps.ToString("F3");
    string Result(string name,List<(double Time,double Rate)> s)=>s.Count==0?"":$"{name} 평균 {RateText(Average(s),useMbps)} {Unit(useMbps)}";
    void SetUnit(bool mbps,bool save)
    {
        useMbps=mbps;
        var selected=mbps?mbpsButton:gbpsButton;
        var other=mbps?gbpsButton:mbpsButton;
        other.ClearValue(BackgroundProperty);other.ClearValue(BorderBrushProperty);
        selected.Background=Paint("#59406e");selected.BorderBrush=Paint("#a875db");
        up.SetUnit(mbps);down.SetUnit(mbps);plot.SetUnit(mbps);
        if(summary.Text.Length>0)summary.Text=string.Join("   |   ",new[]{Result("업로드",upSamples),Result("다운로드",downSamples)}.Where(s=>s.Length>0));
        if(save)Save();
    }
    async Task Measure(string exe,string h,int p,int t,string mode,CancellationToken token,IPAddress? binding)
    {
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);deadline.CancelAfter(TimeSpan.FromSeconds(t+20));var ct=deadline.Token;
        var psi=new ProcessStartInfo(exe){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,WorkingDirectory=System.IO.Path.GetDirectoryName(exe)!};
        foreach(var arg in new[]{"-c",h,"-p",p.ToString(CultureInfo.InvariantCulture),"-t",t.ToString(CultureInfo.InvariantCulture),"-i","1","--forceflush","--json-stream"})psi.ArgumentList.Add(arg);
        NetworkCards.AddBind(psi,binding);
        if(mode=="down")psi.ArgumentList.Add("-R");if(mode=="bidir")psi.ArgumentList.Add("--bidir");
        using var proc=Process.Start(psi)??throw new InvalidOperationException("iPerf3 실행 실패");
        using var registration=ct.Register(()=>{try{if(!proc.HasExited)proc.Kill(true);}catch{}});
        var errors=proc.StandardError.ReadToEndAsync();string? line;string? error=null;int intervals=0;
        try
        {
            while((line=await proc.StandardOutput.ReadLineAsync(ct))!=null)
            {
                ct.ThrowIfCancellationRequested();
                if(string.IsNullOrWhiteSpace(line))continue;
                using var json=JsonDocument.Parse(line);var root=json.RootElement;
                if(!root.TryGetProperty("event",out var ev)||!root.TryGetProperty("data",out var data))continue;
                var kind=ev.GetString();
                if(kind=="error"){error=data.ToString();continue;}
                if(kind!="interval")continue;
                if(!data.TryGetProperty("sum",out var sum))continue;
                if(mode=="bidir")
                {
                    if(!data.TryGetProperty("sum_bidir_reverse",out var reverse))throw new InvalidOperationException("양방향 출력 형식이 지원되지 않습니다.");
                    AddSample(sum,true);AddSample(reverse,false);
                }
                else AddSample(sum,mode=="up");
                intervals++;
            }
            await proc.WaitForExitAsync(ct);var stderr=await errors;ct.ThrowIfCancellationRequested();
            if(proc.ExitCode!=0||error!=null||intervals==0)throw new InvalidOperationException(error??(string.IsNullOrWhiteSpace(stderr)?"측정 결과 없음. iPerf3 3.17 이상 및 서버 연결을 확인하세요.":stderr.Trim()));
            if(mode!="down"&&upSamples.Count>0)up.Set(Average(upSamples));
            if(mode!="up"&&downSamples.Count>0)down.Set(Average(downSamples));
        }
        finally{try{if(!proc.HasExited)proc.Kill(true);}catch{}}
    }
    void AddSample(JsonElement sum,bool upload)
    {
        if(sum.TryGetProperty("omitted",out var omitted)&&omitted.ValueKind==JsonValueKind.True)return;
        double rate=sum.GetProperty("bits_per_second").GetDouble()/1e9;
        double duration=sum.GetProperty("seconds").GetDouble();
        if(!double.IsFinite(rate)||rate<0||!double.IsFinite(duration)||duration<=0)return;
        var list=upload?upSamples:downSamples;list.Add((duration,rate));
        (upload?up:down).Set(rate);
        plot.Add(upload,list.Sum(x=>x.Time),rate);
    }
    sealed class UniformGridCompat : System.Windows.Controls.Primitives.UniformGrid {public UniformGridCompat(int columns){Columns=columns;Rows=1;}}
    static FormattedText Text(string s,double size,Brush brush,Visual v)=>new(s,CultureInfo.CurrentCulture,FlowDirection.LeftToRight,new Typeface("Malgun Gothic"),size,brush,VisualTreeHelper.GetDpi(v).PixelsPerDip);
    sealed class Gauge(string label,Brush accent):FrameworkElement
    {
        static readonly Brush Rim=new SolidColorBrush(Color.FromRgb(99,120,143));
        static readonly Brush FaceEdge=new SolidColorBrush(Color.FromRgb(15,24,36));
        static readonly Brush Track=new SolidColorBrush(Color.FromRgb(63,82,103));
        static readonly Brush Minor=new SolidColorBrush(Color.FromRgb(126,146,169));
        static readonly Brush Major=new SolidColorBrush(Color.FromRgb(226,235,246));
        double? value;double limit=2.5;bool mbps;
        public void SetUnit(bool m){mbps=m;InvalidateVisual();}
        public void Reset(){value=null;limit=2.5;InvalidateVisual();}
        public void Set(double n){value=n;while(n>limit&&limit<1000)limit=limit==2.5?5:limit*2;InvalidateVisual();}
        protected override void OnRender(DrawingContext dc)
        {
            double w=ActualWidth,h=ActualHeight;if(w<40||h<40)return;
            double scale=Math.Min(w/250,h/284);
            dc.PushTransform(new TranslateTransform((w-250*scale)/2,(h-284*scale)/2));
            dc.PushTransform(new ScaleTransform(scale,scale));
            void Center(string s,double size,Brush color,double y,bool bold=false)
            {
                var ft=new FormattedText(s,CultureInfo.CurrentCulture,FlowDirection.LeftToRight,new Typeface(new FontFamily("Malgun Gothic"),FontStyles.Normal,bold?FontWeights.Bold:FontWeights.Normal,FontStretches.Normal),size,color,VisualTreeHelper.GetDpi(this).PixelsPerDip);
                dc.DrawText(ft,new Point((250-ft.Width)/2,y));
            }
            var parts=label.Split('·',2);
            Center(parts[0].Trim(),17,accent,0,true);
            if(parts.Length>1)Center(parts[1].Trim(),11,Muted,21);
            var c=new Point(125,156);
            var face=new RadialGradientBrush(Color.FromRgb(39,58,76),Color.FromRgb(16,24,36));
            dc.DrawEllipse(FaceEdge,new Pen(Rim,2),c,119,119);
            dc.DrawEllipse(face,new Pen(Track,1.5),c,111,111);
            Point P(double angle,double radius)=>new(c.X+radius*Math.Cos(angle*Math.PI/180),c.Y+radius*Math.Sin(angle*Math.PI/180));
            void Arc(double fraction,Brush color,double thick)
            {
                if(fraction<=0)return;var g=new StreamGeometry();
                using(var ctx=g.Open()){ctx.BeginFigure(P(135,98),false,false);ctx.ArcTo(P(135+270*fraction,98),new Size(98,98),0,270*fraction>180,SweepDirection.Clockwise,true,false);}
                dc.DrawGeometry(null,new Pen(color,thick){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round},g);
            }
            Arc(1,Track,13);Arc(Math.Clamp((value??0)/limit,0,1),accent,13);
            for(int i=0;i<=25;i++)
            {
                double angle=135+i*10.8;bool major=i%5==0;
                dc.DrawLine(new Pen(major?Major:Minor,major?2:1),P(angle,85),P(angle,major?73:79));
                if(major)
                {
                    var pos=P(angle,62);var n=limit*i/25;
                    var ft=Text(mbps?(n*1000).ToString("0"):n.ToString("0.#"),9,Major,this);
                    dc.DrawText(ft,new Point(pos.X-ft.Width/2,pos.Y-ft.Height/2));
                }
            }
            var readout=value.HasValue?RateText(value.Value,mbps):"—";
            var size=mbps?(readout.Length>6?27:34):(readout.Length>6?30:40);
            Center(readout,size,Brushes.White,135,true);
            Center(Unit(mbps),15,accent,181,true);
            Center(value.HasValue?$"{value.Value*125:F1} MB/s":"— MB/s",14,Major,209);
            Center($"범위 0–{(mbps?limit*1000:limit):g} {Unit(mbps)}",10,Muted,247);
            dc.Pop();dc.Pop();
        }
    }
    sealed class Plot:FrameworkElement
    {
        readonly List<Point> u=new(),d=new();
        bool mbps;
        public void SetUnit(bool m){mbps=m;InvalidateVisual();}
        public void Clear(){u.Clear();d.Clear();InvalidateVisual();}
        public void Add(bool upload,double sec,double rate){(upload?u:d).Add(new Point(sec,rate));InvalidateVisual();}
        protected override void OnRender(DrawingContext dc)
        {
            double w=ActualWidth,h=ActualHeight;if(w<70||h<70)return;
            var all=u.Concat(d).ToArray();double ymax=Math.Max(2.5,all.Select(p=>p.Y).DefaultIfEmpty(0).Max()*1.1),xmax=Math.Max(1,all.Select(p=>p.X).DefaultIfEmpty(1).Max());
            double left=mbps?57:45,right=w-10,top=25,bottom=h-20;
            dc.DrawText(Text($"실시간 {Unit(mbps)}   ·   업로드 / 다운로드",13,Muted,this),new Point(4,1));
            for(int i=0;i<=4;i++){double y=bottom-(bottom-top)*i/4;dc.DrawLine(new Pen(new SolidColorBrush(Color.FromRgb(59,76,96)),1),new Point(left,y),new Point(right,y));dc.DrawText(Text(mbps?(ymax*i/4*1000).ToString("0"):(ymax*i/4).ToString("F1"),10,Muted,this),new Point(4,y-6));}
            foreach(var (pts,color) in new[]{(u,Blue),(d,Green)})
            {
                Point Map(Point p)=>new(left+(right-left)*p.X/xmax,bottom-(bottom-top)*p.Y/ymax);
                var pen=new Pen(color,2);
                for(int i=0;i<pts.Count;i++){var pos=Map(pts[i]);dc.DrawEllipse(color,null,pos,2,2);if(i>0)dc.DrawLine(pen,Map(pts[i-1]),pos);}
            }
            dc.DrawText(Text("0초",10,Muted,this),new Point(left,bottom+3));dc.DrawText(Text($"{xmax:F0}초",10,Muted,this),new Point(Math.Max(left,right-36),bottom+3));
        }
    }
}
