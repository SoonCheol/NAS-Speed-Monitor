using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;

namespace NasSpeedMonitor;

internal static class AppTheme
{
    static Brush Paint(string hex)=>(Brush)new BrushConverter().ConvertFromString(hex)!;
    internal static ImageSource AppIcon {get;}=LoadIcon();
    static ImageSource LoadIcon()
    {
        var image=BitmapFrame.Create(new Uri("pack://application:,,,/Assets/app.ico",UriKind.Absolute),BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);
        image.Freeze();return image;
    }
    internal static void ConfigureDialog(Window w)
    {
        w.Background=Paint("#25252d");w.Foreground=Paint("#f0edf5");w.FontFamily=new FontFamily("Malgun Gothic");w.FontSize=14;
        w.Icon=AppIcon;w.WindowStyle=WindowStyle.None;w.ResizeMode=ResizeMode.NoResize;
        WindowChrome.SetWindowChrome(w,new WindowChrome{CaptionHeight=34,ResizeBorderThickness=new Thickness(0),GlassFrameThickness=new Thickness(0),CornerRadius=new CornerRadius(12),UseAeroCaptionButtons=false});
    }
    internal static void SetDialogContent(Window w,string title,UIElement content)
    {
        var shell=new DockPanel{Background=Paint("#25252d")};
        var bar=new DockPanel{Height=34,Background=Paint("#342d40")};
        var close=new Button{Content="×",Width=34,Height=26,ToolTip="닫기",Focusable=false,FontSize=16};
        MainWindow.StyleButton(close,false,true,true);close.Margin=new Thickness(0,3,6,3);close.Padding=new Thickness(0);
        WindowChrome.SetIsHitTestVisibleInChrome(close,true);close.Click+=(_,_)=>w.Close();
        DockPanel.SetDock(close,Dock.Right);bar.Children.Add(close);
        var identity=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(10,0,0,0)};
        identity.Children.Add(new Image{Source=AppIcon,Width=18,Height=18,Margin=new Thickness(0,0,7,0)});
        identity.Children.Add(new TextBlock{Text=title,FontSize=13,FontWeight=FontWeights.SemiBold,VerticalAlignment=VerticalAlignment.Center});
        bar.Children.Add(identity);
        DockPanel.SetDock(bar,Dock.Top);shell.Children.Add(bar);shell.Children.Add(content);
        shell.SizeChanged+=(_,_)=>{if(shell.ActualWidth>0&&shell.ActualHeight>0)shell.Clip=new RectangleGeometry(new Rect(0,0,shell.ActualWidth,shell.ActualHeight),8,8);};
        w.Content=new Border{BorderBrush=Paint("#141219"),BorderThickness=new Thickness(2),CornerRadius=new CornerRadius(12),Child=new Border{BorderBrush=Paint("#e7e1ed"),BorderThickness=new Thickness(2),CornerRadius=new CornerRadius(10),Child=shell}};
    }
}
