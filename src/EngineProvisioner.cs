using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;

namespace NasSpeedMonitor;

// Download directly from the upstream Windows build release; do not redistribute
// the third-party binaries as part of our public release.
internal static class EngineProvisioner
{
    const string EngineVersion="3.21";
    const string Url="https://github.com/ar51an/iperf3-win-builds/releases/download/3.21/iperf-3.21-win64.zip";
    const string Sha256="9b73b7e0e0326347b5f4ac4f6a1fc34fe60a5966e5fd172c7bfcd0e1cc93e709";
    static readonly string Root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"NAS-Speed-Monitor","engine");
    static readonly SemaphoreSlim Gate=new(1,1);
    static readonly HttpClient Http=new(){Timeout=TimeSpan.FromMinutes(3)};
    static string? Locate(string dir)
    {
        if(!Directory.Exists(dir))return null;
        return Directory.EnumerateFiles(dir,"iperf3.exe",SearchOption.AllDirectories).FirstOrDefault();
    }
    internal static async Task<string> PrepareAsync(CancellationToken token=default)
    {
        await Gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var final=Path.Combine(Root,EngineVersion);
            var cached=Locate(final);
            if(cached!=null)return cached;
            Directory.CreateDirectory(Root);
            var stage=Path.Combine(Root,"download-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(stage);
            try
            {
                var zip=Path.Combine(stage,"engine.zip");
                using(var response=await Http.GetAsync(Url,HttpCompletionOption.ResponseHeadersRead,token).ConfigureAwait(false))
                {
                    response.EnsureSuccessStatusCode();
                    if(response.Content.Headers.ContentLength is > 10_000_000)throw new InvalidDataException("측정 엔진 파일이 너무 큽니다.");
                    await using var input=await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
                    await using var output=new FileStream(zip,FileMode.CreateNew,FileAccess.Write,FileShare.None,81920,true);
                    var buffer=new byte[81920];long total=0;int count;
                    while((count=await input.ReadAsync(buffer.AsMemory(),token).ConfigureAwait(false))>0)
                    {
                        total+=count;if(total>10_000_000)throw new InvalidDataException("측정 엔진 파일이 너무 큽니다.");
                        await output.WriteAsync(buffer.AsMemory(0,count),token).ConfigureAwait(false);
                    }
                }
                using(var stream=File.OpenRead(zip))
                    if(!Convert.ToHexString(SHA256.HashData(stream)).Equals(Sha256,StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("측정 엔진 SHA-256 불일치");
                var extracted=Path.Combine(stage,"payload");
                ZipFile.ExtractToDirectory(zip,extracted);
                var executable=Locate(extracted)??throw new InvalidDataException("iperf3.exe가 없습니다.");
                var psi=new ProcessStartInfo(executable){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,WorkingDirectory=Path.GetDirectoryName(executable)!};
                psi.ArgumentList.Add("--version");
                using(var proc=Process.Start(psi)??throw new InvalidOperationException("측정 엔진 실행 실패"))
                {
                    using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);timeout.CancelAfter(TimeSpan.FromSeconds(15));
                    using var registration=timeout.Token.Register(()=>{try{if(!proc.HasExited)proc.Kill(true);}catch{}});
                    var stdout=proc.StandardOutput.ReadToEndAsync();var stderr=proc.StandardError.ReadToEndAsync();
                    await proc.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
                    var version=await stdout.ConfigureAwait(false);var error=await stderr.ConfigureAwait(false);
                    if(proc.ExitCode!=0||!version.Contains("iperf 3.21",StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("측정 엔진 버전 확인 실패: "+error);
                }
                token.ThrowIfCancellationRequested();
                try{Directory.Move(extracted,final);}
                catch(IOException) when(Locate(final)!=null){}
                return Locate(final)??throw new InvalidDataException("측정 엔진 설치 실패");
            }
            finally{try{Directory.Delete(stage,true);}catch{}}
        }
        finally{Gate.Release();}
    }
}
