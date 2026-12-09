using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace NasSpeedMonitor;

internal sealed class UpdateWindow : Window
{
    static Brush Paint(string hex)=>(Brush)new BrushConverter().ConvertFromString(hex)!;
    readonly TextBlock heading=new(){FontSize=19,FontWeight=FontWeights.SemiBold,Foreground=Paint("#f0edf5"),TextWrapping=TextWrapping.Wrap};
    readonly TextBlock description=new(){Foreground=Paint("#c7b9d5"),TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,16)};
    readonly TextBlock state=new(){Foreground=Paint("#f0edf5"),TextWrapping=TextWrapping.Wrap};
    readonly TextBlock amount=new(){Foreground=Paint("#c7b9d5"),HorizontalAlignment=HorizontalAlignment.Right};
    readonly ProgressBar progress=new(){Height=16,Minimum=0,Maximum=100,Foreground=Paint("#a875db"),Background=Paint("#302e39"),Margin=new Thickness(0,8,0,6)};
    readonly StackPanel buttons=new(){Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,16,0,0)};
    bool busy;
    UpdateWindow(string title)
    {
        Title=title;Width=480;SizeToContent=SizeToContent.Height;ResizeMode=ResizeMode.NoResize;ShowInTaskbar=false;
        AppTheme.ConfigureDialog(this);
        var content=new StackPanel{Margin=new Thickness(22)};
        content.Children.Add(heading);content.Children.Add(description);content.Children.Add(state);content.Children.Add(progress);content.Children.Add(amount);content.Children.Add(buttons);
        AppTheme.SetDialogContent(this,title,content);
        Closing+=(_,e)=>{if(busy)e.Cancel=true;};
    }
    Button AddButton(string text,Action action)
    {
        var b=new Button{Content=text,MinWidth=88,Padding=new Thickness(12,6,12,6),Margin=new Thickness(8,0,0,0),Background=Paint("#4d455a"),Foreground=Brushes.White,BorderBrush=Paint("#776587")};
        b.ClearValue(BackgroundProperty);b.ClearValue(ForegroundProperty);b.ClearValue(BorderBrushProperty);
        MainWindow.StyleButton(b);b.Margin=new Thickness(8,0,0,0);
        b.Click+=(_,_)=>action();buttons.Children.Add(b);return b;
    }
    void Report(string stage,long bytes,long? total)
    {
        state.Text=stage;
        if(bytes<0){progress.IsIndeterminate=true;amount.Text="";return;}
        if(total is >0)
        {
            double percent=Math.Clamp(100.0*bytes/total.Value,0,100);
            progress.IsIndeterminate=false;progress.Value=percent;
            amount.Text=$"{bytes/1048576.0:F1} / {total.Value/1048576.0:F1} MiB  ·  {percent:F1}%";
        }
        else
        {
            progress.IsIndeterminate=true;amount.Text=bytes>0?$"{bytes/1048576.0:F1} MiB":"";
        }
    }
    internal static bool? ConfirmDownload(Window owner,SelfUpdate.Release release,Func<bool> save)
    {
        var w=new UpdateWindow("NAS Speed Monitor · 업데이트"){Owner=owner,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        w.heading.Text="새 버전을 설치할 수 있습니다.";
        w.description.Text=$"현재 v{SelfUpdate.Current.ToString(3)}  →  새 버전 v{release.Version.ToString(3)}";
        w.state.Text="설치를 누르면 다운로드 후 자동 설치합니다.";
        if(release.Size>0)w.amount.Text=$"다운로드 크기: {release.Size/1048576.0:F1} MiB";
        var cancel=w.AddButton("취소",()=>w.DialogResult=false);
        var install=w.AddButton("설치",()=>{});
        install.Click+=async (_,_)=>{
            if(w.busy)return;
            if(!save()){w.state.Text="설정 저장에 실패했습니다. 설치하지 않았습니다.";return;}
            w.busy=true;install.IsEnabled=false;cancel.IsEnabled=false;
            try
            {
                await SelfUpdate.DownloadAndStart(release,w.Report);
                w.busy=false;w.DialogResult=true;
            }
            catch(Exception ex)
            {
                w.busy=false;w.progress.IsIndeterminate=false;w.state.Text="업데이트 실패: "+ex.Message;
                w.amount.Text="기존 버전 유지";install.Content="다시 시도";install.IsEnabled=true;cancel.Content="닫기";cancel.IsEnabled=true;
            }
        };
        return w.ShowDialog();
    }
    internal static void RunInstaller(Action<Action<string,long,long?>> apply)
    {
        var app=new Application{ShutdownMode=ShutdownMode.OnMainWindowClose};
        var w=new UpdateWindow("NAS Speed Monitor · 설치"){WindowStartupLocation=WindowStartupLocation.CenterScreen,Topmost=true,ShowInTaskbar=true};
        w.heading.Text="새 버전 설치";
        w.description.Text="다운로드가 완료되었습니다. 프로그램 파일을 교체합니다.";
        w.busy=true;w.Report("설치 준비 중…",-1,null);
        w.Loaded+=async (_,_)=>{
            try
            {
                await Task.Run(()=>apply((message,bytes,total)=>w.Dispatcher.Invoke(()=>w.Report(message,bytes,total))));
                w.heading.Text="업데이트 완료";
                w.Report("새 버전이 실행되었습니다.",1,1);
                w.amount.Text="100%";
                await Task.Delay(1200);
                w.busy=false;w.Close();
            }
            catch(Exception ex)
            {
                w.busy=false;w.progress.IsIndeterminate=false;w.heading.Text="설치 실패";
                w.state.Text=ex.Message;w.amount.Text="";
                w.AddButton("닫기",w.Close);
            }
        };
        app.Run(w);
    }
}
