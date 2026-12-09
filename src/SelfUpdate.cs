using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;

namespace NasSpeedMonitor;

internal static class SelfUpdate
{
    const string Repo="SoonCheol/NAS-Speed-Monitor";
    const string Asset="NAS-Speed-Monitor.exe";
    const string Prefix=".nas-speed-update-";
    static readonly HttpClient Http=new(){Timeout=TimeSpan.FromMinutes(10)};
    internal static Version Current=>Assembly.GetExecutingAssembly().GetName().Version??new Version(0,1,1);
    internal sealed record Release(Version Version,string ExeUrl,string HashUrl,long Size);
    static SelfUpdate(){Http.DefaultRequestHeaders.UserAgent.ParseAdd("NAS-Speed-Monitor/"+Current.ToString(3));}
    internal static async Task<Release?> Find()
    {
        using var cts=new CancellationTokenSource(TimeSpan.FromSeconds(12));
        using var response=await Http.GetAsync($"https://api.github.com/repos/{Repo}/releases/latest",cts.Token);
        if(response.StatusCode==System.Net.HttpStatusCode.NotFound)return null;
        response.EnsureSuccessStatusCode();
        using var doc=JsonDocument.Parse(await response.Content.ReadAsStringAsync(cts.Token));
        var root=doc.RootElement;var tag=root.GetProperty("tag_name").GetString()??"";
        if(!Regex.IsMatch(tag,@"^v\d+\.\d+\.\d+$")||!Version.TryParse(tag[1..],out var version))throw new InvalidDataException("릴리스 버전 형식 오류");
        if(version<=new Version(Current.Major,Current.Minor,Current.Build))return null;
        string GetAsset(string name)
        {
            var expected=$"https://github.com/{Repo}/releases/download/{tag}/{name}";
            foreach(var item in root.GetProperty("assets").EnumerateArray())
                if(item.GetProperty("name").GetString()==name&&item.GetProperty("browser_download_url").GetString()==expected)return expected;
            throw new InvalidDataException("릴리스 파일 누락: "+name);
        }
        var size=root.GetProperty("assets").EnumerateArray().Where(x=>x.GetProperty("name").GetString()==Asset).Select(x=>x.GetProperty("size").GetInt64()).FirstOrDefault();
        return new Release(version,GetAsset(Asset),GetAsset(Asset+".sha256"),size);
    }
    static string ExePath()=>Environment.ProcessPath??throw new InvalidOperationException("실행 파일 경로 없음");
    static string Hash(string path){using var input=File.OpenRead(path);return Convert.ToHexString(SHA256.HashData(input));}
    static bool IsHash(string s)=>Regex.IsMatch(s,@"\A[0-9a-fA-F]{64}\z");
    internal static async Task DownloadAndStart(Release release,Action<string,long,long?> report)
    {
        var target=ExePath();
        if(!target.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("EXE 배포본에서만 업데이트할 수 있습니다.");
        var dir=Path.Combine(Path.GetDirectoryName(target)!,Prefix+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var downloaded=Path.Combine(dir,"new.exe");var helper=Path.Combine(dir,"helper.exe");bool started=false;
        try
        {
            using var cts=new CancellationTokenSource(TimeSpan.FromMinutes(10));
            report("검증 정보 받는 중…",0,null);
            var expected=(await Http.GetStringAsync(release.HashUrl,cts.Token)).Trim();
            if(!IsHash(expected))throw new InvalidDataException("SHA-256 파일 형식 오류");
            using(var response=await Http.GetAsync(release.ExeUrl,HttpCompletionOption.ResponseHeadersRead,cts.Token))
            {
                response.EnsureSuccessStatusCode();
                if(response.Content.Headers.ContentLength is > 536870912)throw new InvalidDataException("업데이트 파일이 너무 큽니다.");
                await using var source=await response.Content.ReadAsStreamAsync(cts.Token);
                await using var output=new FileStream(downloaded,FileMode.CreateNew,FileAccess.Write,FileShare.None,81920,true);
                var buffer=new byte[81920];long total=0;int count;
                long? length=response.Content.Headers.ContentLength??(release.Size>0?release.Size:(long?)null);
                var clock=Stopwatch.StartNew();
                report("다운로드 중…",0,length);
                while((count=await source.ReadAsync(buffer.AsMemory(),cts.Token))>0)
                {
                    total+=count;if(total>536870912)throw new InvalidDataException("업데이트 파일이 너무 큽니다.");
                    await output.WriteAsync(buffer.AsMemory(0,count),cts.Token);
                    if(clock.ElapsedMilliseconds>=100){report("다운로드 중…",total,length);clock.Restart();}
                }
                if(length.HasValue&&total!=length.Value)throw new InvalidDataException("다운로드 파일 크기 불일치");
                report("다운로드 완료",total,total);
            }
            report("SHA-256 파일 검증 중…",-1,null);
            await Task.Run(()=>{
                if(!Hash(downloaded).Equals(expected,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("업데이트 SHA-256 불일치");
                File.Copy(target,helper);
            });
            report("검증 완료 · 설치 준비",-1,null);
            await Task.Yield();
            var psi=new ProcessStartInfo(helper){UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(target)!};
            foreach(var arg in new[]{"--apply-update",target,Environment.ProcessId.ToString(),expected})psi.ArgumentList.Add(arg);
            using var proc=Process.Start(psi)??throw new InvalidOperationException("업데이트 실행 실패");
            started=true;
        }
        finally{if(!started)try{Directory.Delete(dir,true);}catch{}}
    }
    static bool ValidDir(string dir,string target)
    {
        var name=Path.GetFileName(dir);
        return name.StartsWith(Prefix,StringComparison.Ordinal)&&Guid.TryParseExact(name[Prefix.Length..],"N",out _)&&
            string.Equals(Path.GetDirectoryName(dir),Path.GetDirectoryName(target),StringComparison.OrdinalIgnoreCase);
    }
    static void WaitFor(int pid)
    {
        Process? p=null;
        try{p=Process.GetProcessById(pid);}catch(ArgumentException){return;}
        using(p){if(!p.WaitForExit(30000))throw new TimeoutException("이전 프로그램이 종료되지 않았습니다.");}
    }
    internal static void Apply(string[] args)=>UpdateWindow.RunInstaller(report=>ApplyCore(args,report));
    static void ApplyCore(string[] args,Action<string,long,long?> report)
    {
        string target="",backup="";bool replaced=false;
        try
        {
            target=Path.GetFullPath(args[1]);var dir=Path.GetDirectoryName(ExePath())!;
            if(!ValidDir(dir,target)||!string.Equals(Path.GetFileName(ExePath()),"helper.exe",StringComparison.OrdinalIgnoreCase)||!int.TryParse(args[2],out var pid)||!IsHash(args[3]))throw new InvalidDataException("잘못된 업데이트 요청");
            var downloaded=Path.Combine(dir,"new.exe");backup=Path.Combine(dir,"previous.exe");
            report("기존 프로그램 종료 대기…",-1,null);
            WaitFor(pid);
            report("설치 파일 검증 중…",-1,null);
            if(!Hash(downloaded).Equals(args[3],StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("업데이트 파일 검증 실패");
            report("새 버전 설치 중…",-1,null);
            File.Replace(downloaded,target,backup);replaced=true;
            report("설치 완료 · 새 버전 실행 중…",-1,null);
            var psi=new ProcessStartInfo(target){UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(target)!};
            foreach(var arg in new[]{"--finish-update",dir,Environment.ProcessId.ToString()})psi.ArgumentList.Add(arg);
            using var p=Process.Start(psi)??throw new InvalidOperationException("새 버전 실행 실패");
            if(p.WaitForExit(1500))throw new InvalidOperationException("새 버전이 실행 직후 종료되었습니다.");
        }
        catch(Exception ex)
        {
            string message="업데이트 실패: "+ex.Message;
            if(replaced)
            {
                try{File.Replace(backup,target,null);Process.Start(new ProcessStartInfo(target){UseShellExecute=true});message+="\n이전 버전으로 복원했습니다.";}
                catch(Exception rollback){message+="\n자동 복원 실패: "+rollback.Message+"\n백업: "+backup;}
            }
            throw new InvalidOperationException(message,ex);
        }
    }
    internal static void CleanupLater(string dir,string pidText)
    {
        try
        {
            dir=Path.GetFullPath(dir);
            if(!ValidDir(dir,ExePath())||!int.TryParse(pidText,out var pid))return;
            // Run after the helper has finished checking the new process.
            _=Task.Run(()=>{try{WaitFor(pid);foreach(var name in new[]{"helper.exe","previous.exe","new.exe"})File.Delete(Path.Combine(dir,name));Directory.Delete(dir,false);}catch{}});
        }catch{}
    }
}
