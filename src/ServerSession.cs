using System.Diagnostics;
using System.Globalization;
using System.IO;

namespace NasSpeedMonitor;

// Owned by the application, not by an options dialog. Calls are made on the UI thread.
internal sealed class ServerSession
{
    CancellationTokenSource? session;
    Process? process;
    internal bool Running=>session!=null;
    internal bool Listening{get;private set;}
    internal int Port{get;private set;}
    internal string Status{get;private set;}="서버 중지됨";
    internal event Action? Changed;
    void Notify(string status,bool listening=false){Status=status;Listening=listening;Changed?.Invoke();}
    internal void Stop()
    {
        if(session==null)return;
        session.Cancel();
        Kill(process);
        Notify("서버 중지 중…");
    }
    static void Kill(Process? p){try{if(p!=null&&!p.HasExited)p.Kill(true);}catch{}}
    internal async Task StartAsync(int port,System.Net.IPAddress? bind=null)
    {
        if(Running)return;
        using var cts=new CancellationTokenSource();session=cts;Port=port;
        string final="서버 중지됨";
        Notify("측정 엔진 준비 중…");
        try
        {
            var exe=await EngineProvisioner.PrepareAsync(cts.Token);
            cts.Token.ThrowIfCancellationRequested();
            var psi=new ProcessStartInfo(exe){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,WorkingDirectory=Path.GetDirectoryName(exe)!};
            foreach(var arg in new[]{"-s","-p",port.ToString(CultureInfo.InvariantCulture),"--forceflush"})psi.ArgumentList.Add(arg);
            NetworkCards.AddBind(psi,bind);
            using var p=Process.Start(psi)??throw new InvalidOperationException("서버 실행 실패");
            process=p;
            using var registration=cts.Token.Register(()=>Kill(p));
            var ui=System.Windows.Threading.Dispatcher.CurrentDispatcher;
            p.OutputDataReceived+=(_,e)=>{
                if(e.Data?.Contains("Server listening",StringComparison.OrdinalIgnoreCase)==true)
                    ui.BeginInvoke(new Action(()=>{if(session==cts&&!cts.IsCancellationRequested)Notify($"서버 연결 대기 중 · TCP {port}",true);}));
            };
            p.BeginOutputReadLine();
            var errors=p.StandardError.ReadToEndAsync();
            Notify($"서버 시작 중 · TCP {port}");
            await p.WaitForExitAsync();
            var err=await errors;
            if(!cts.IsCancellationRequested)final=$"서버 종료 ({p.ExitCode}) · {err.Trim()}";
        }
        catch(OperationCanceledException){}
        catch(Exception ex){if(!cts.IsCancellationRequested)final="서버 시작 실패: "+ex.Message;}
        finally{Kill(process);process=null;session=null;Notify(final);}
    }
}
