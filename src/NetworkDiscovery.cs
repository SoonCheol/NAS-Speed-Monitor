using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.Json;

namespace NasSpeedMonitor;

internal static class NetworkDiscovery
{
    internal record LocalAddress(string Adapter,IPAddress Address,int Prefix,string AdapterId);
    internal static List<LocalAddress> LocalAddresses()
    {
        var rows=new List<LocalAddress>();
        foreach(var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if(nic.OperationalStatus!=OperationalStatus.Up||nic.NetworkInterfaceType==NetworkInterfaceType.Loopback)continue;
            try
            {
                foreach(var ip in nic.GetIPProperties().UnicastAddresses)
                    if(!IPAddress.IsLoopback(ip.Address)&&(ip.Address.AddressFamily==AddressFamily.InterNetwork||ip.Address.AddressFamily==AddressFamily.InterNetworkV6))
                        rows.Add(new LocalAddress(nic.Name,ip.Address,ip.PrefixLength,nic.Id));
            }
            catch(NetworkInformationException){}
        }
        return rows.OrderBy(x=>x.Address.AddressFamily).ThenBy(x=>x.Adapter).ThenBy(x=>x.Address.ToString()).ToList();
    }
    static uint Number(IPAddress a)=>System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(a.GetAddressBytes());
    static IPAddress Address(uint a)
    {
        var bytes=new byte[4];System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(bytes,a);return new IPAddress(bytes);
    }
    static bool Private(IPAddress a)
    {
        var b=a.GetAddressBytes();return b.Length==4&&(b[0]==10||b[0]==172&&b[1]>=16&&b[1]<=31||b[0]==192&&b[1]==168);
    }
    internal static IReadOnlyList<IPAddress> Candidates(string adapterId="")
    {
        var local=LocalAddresses().Where(x=>x.Address.AddressFamily==AddressFamily.InterNetwork).ToArray();
        var own=local.Select(x=>Number(x.Address)).ToHashSet();var all=new HashSet<uint>();
        foreach(var row in local.Where(x=>(adapterId.Length==0||x.AdapterId==adapterId)&&Private(x.Address)&&x.Prefix>0&&x.Prefix<32))
        {
            int prefix=Math.Max(24,row.Prefix);
            uint mask=uint.MaxValue<<(32-prefix),baseIp=Number(row.Address)&mask,last=baseIp|~mask;
            uint first=prefix==31?baseIp:baseIp+1,end=prefix==31?last:last-1;
            for(uint i=first;i<=end;i++){if(!own.Contains(i)&&Private(Address(i)))all.Add(i);}
        }
        return all.OrderBy(x=>x).Select(Address).ToArray();
    }
    internal static async Task<int> ScanAsync(string exe,int port,IProgress<(int Done,int Total,IPAddress? Found)> progress,CancellationToken token,string adapterId="")
    {
        var candidates=Candidates(adapterId);
        if(candidates.Count==0)throw new InvalidOperationException("검색 가능한 사설 IPv4 네트워크가 없습니다.");
        int done=0,found=0;
        await Parallel.ForEachAsync(candidates,new ParallelOptions{MaxDegreeOfParallelism=16,CancellationToken=token},async (ip,ct)=>{
            var bind=adapterId.Length==0?null:NetworkCards.PickSource(adapterId,ip);
            bool valid=(adapterId.Length==0||bind!=null)&&await Probe(exe,ip,port,ct,bind);
            if(valid)Interlocked.Increment(ref found);
            progress.Report((Interlocked.Increment(ref done),candidates.Count,valid?ip:null));
        });
        return found;
    }
    static async Task<bool> Probe(string exe,IPAddress ip,int port,CancellationToken token,IPAddress? bind)
    {
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(token);deadline.CancelAfter(TimeSpan.FromSeconds(4));
        var psi=new ProcessStartInfo(exe){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,WorkingDirectory=Path.GetDirectoryName(exe)!};
        foreach(var a in new[]{"-c",ip.ToString(),"-p",port.ToString(CultureInfo.InvariantCulture),"--connect-timeout","400","-t","1","-b","1M","-J"})psi.ArgumentList.Add(a);
        NetworkCards.AddBind(psi,bind);
        try
        {
            using var p=Process.Start(psi);
            if(p==null)return false;
            using var reg=deadline.Token.Register(()=>{try{if(!p.HasExited)p.Kill(true);}catch{}});
            var stdout=p.StandardOutput.ReadToEndAsync();var stderr=p.StandardError.ReadToEndAsync();
            try{await p.WaitForExitAsync(deadline.Token);var json=await stdout;await stderr;
                if(p.ExitCode!=0)return false;
                using var doc=JsonDocument.Parse(json);
                return !doc.RootElement.TryGetProperty("error",out _)&&doc.RootElement.TryGetProperty("end",out var end)&&end.TryGetProperty("sum_received",out _);
            }finally{try{if(!p.HasExited)p.Kill(true);}catch{}}
        }
        catch(OperationCanceledException){token.ThrowIfCancellationRequested();return false;}
        catch(Exception ex) when(ex is System.ComponentModel.Win32Exception or IOException or JsonException or InvalidOperationException){return false;}
    }
}
