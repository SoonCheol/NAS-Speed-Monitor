using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace NasSpeedMonitor;

internal static class NetworkCards
{
    internal record Card(string Id,string Name,string Model,bool Connected,long Speed,List<IPAddress> Addresses)
    {
        internal bool Usable=>Connected&&Addresses.Any(Bindable);
        internal string SpeedText=>!Connected?"미연결":Speed<=0?"속도 미확인":Speed>=1_000_000_000?(Speed/1e9).ToString("0.###",CultureInfo.InvariantCulture)+" Gbps":(Speed/1e6).ToString("0.###",CultureInfo.InvariantCulture)+" Mbps";
    }
    internal static bool Bindable(IPAddress a)=>!IPAddress.IsLoopback(a)&&!a.Equals(IPAddress.Any)&&!a.Equals(IPAddress.IPv6Any)&&!a.IsIPv6LinkLocal&&!a.IsIPv6Multicast;
    internal static List<Card> Read()
    {
        var result=new List<Card>();
        foreach(var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if(nic.NetworkInterfaceType==NetworkInterfaceType.Loopback)continue;
            bool up=nic.OperationalStatus==OperationalStatus.Up;
            long speed=0;var addresses=new List<IPAddress>();
            try{speed=nic.Speed;}catch(NetworkInformationException){}
            try{if(up)addresses=nic.GetIPProperties().UnicastAddresses.Select(x=>x.Address).Where(a=>!IPAddress.IsLoopback(a)).Distinct().ToList();}catch(NetworkInformationException){}
            result.Add(new Card(nic.Id,nic.Name,nic.Description,up,speed,addresses));
        }
        return result.OrderByDescending(x=>x.Connected).ThenBy(x=>x.Name).ToList();
    }
    internal static string Summary(IEnumerable<string> ids)
    {
        var selected=ids.Where(x=>!string.IsNullOrEmpty(x)).ToArray();
        if(selected.Length==0)return "자동";
        var cards=Read();
        return string.Join(" / ",selected.Select(id=>{var c=cards.FirstOrDefault(x=>x.Id==id);return c==null?"선택한 카드 없음":c.Name+" · "+c.SpeedText;}));
    }
    internal static string LabelForAddress(IPAddress address)
    {
        var c=Read().FirstOrDefault(x=>x.Addresses.Contains(address));
        return c==null?"네트워크":c.Name+" · "+c.Model+" · "+c.SpeedText;
    }
    internal static List<IPAddress> SelectedAddresses(IEnumerable<string> ids)
    {
        var set=ids.ToHashSet();
        return Read().Where(x=>set.Contains(x.Id)&&x.Usable).SelectMany(x=>x.Addresses.Where(Bindable)).Distinct().ToList();
    }
    internal static IPAddress? PickSource(string id,IPAddress target)
    {
        var candidates=NetworkDiscovery.LocalAddresses().Where(x=>x.AdapterId==id&&x.Address.AddressFamily==target.AddressFamily&&Bindable(x.Address)).ToList();
        bool SamePrefix(IPAddress a,IPAddress b,int bits)
        {
            var x=a.GetAddressBytes();var y=b.GetAddressBytes();
            if(x.Length!=y.Length||bits<0||bits>x.Length*8)return false;
            for(int i=0;i<bits;i++)if((x[i/8]&(128>>(i%8)))!=(y[i/8]&(128>>(i%8))))return false;
            return true;
        }
        return candidates.OrderByDescending(x=>SamePrefix(x.Address,target,x.Prefix)).ThenByDescending(x=>x.Prefix).Select(x=>x.Address).FirstOrDefault();
    }
    internal static async Task<IPAddress?> ResolveClientAsync(string id,string host,CancellationToken token)
    {
        if(string.IsNullOrEmpty(id))return null;
        if(!Read().Any(x=>x.Id==id&&x.Usable))throw new InvalidOperationException("선택한 네트워크 카드가 연결되지 않았습니다. 옵션에서 변경하세요.");
        var targets=IPAddress.TryParse(host,out var ip)?new[]{ip}:await Dns.GetHostAddressesAsync(host,token);
        foreach(var target in targets.OrderBy(x=>x.AddressFamily==AddressFamily.InterNetwork?0:1))
        {
            var source=PickSource(id,target);
            if(source!=null)return source;
        }
        throw new InvalidOperationException("선택한 카드에 대상 주소와 같은 IP 종류의 주소가 없습니다.");
    }
    internal static void AddBind(ProcessStartInfo psi,IPAddress? address)
    {
        if(address==null)return;
        psi.ArgumentList.Add(address.AddressFamily==AddressFamily.InterNetwork?"-4":"-6");
        psi.ArgumentList.Add("-B");psi.ArgumentList.Add(address.ToString());
    }
}
