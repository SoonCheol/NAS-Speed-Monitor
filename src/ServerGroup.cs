using System.Net;

namespace NasSpeedMonitor;

// Explicit mode starts one separately bound listener per selected local address.
internal sealed class ServerGroup
{
    readonly List<(ServerSession Session,IPAddress? Address)> sessions=new();
    bool starting;
    internal bool Running=>starting||sessions.Any(x=>x.Session.Running);
    internal bool Listening=>sessions.Any(x=>x.Session.Listening);
    internal bool AllInterfaces{get;private set;}=true;
    internal int Port{get;private set;}
    internal IReadOnlyList<string> ListeningAddresses=>sessions.Where(x=>x.Session.Listening&&x.Address!=null).Select(x=>x.Address!.ToString()).ToArray();
    internal string Status{get;private set;}="서버 중지됨";
    internal event Action? Changed;
    void Refresh()
    {
        int listening=sessions.Count(x=>x.Session.Listening);
        var problems=sessions.Where(x=>!x.Session.Running&&x.Session.Status!="서버 중지됨").Select(x=>(x.Address?.ToString()??"자동")+": "+x.Session.Status).ToArray();
        Status=listening>0?$"서버 연결 대기 중 · TCP {Port} · {listening}/{sessions.Count} 리스너":Running?"서버 준비 또는 중지 중…":"서버 중지됨";
        if(problems.Length>0)Status+="\n"+string.Join("\n",problems);
        Changed?.Invoke();
    }
    internal void Stop(){foreach(var item in sessions)item.Session.Stop();}
    internal async Task StartAsync(int port,IReadOnlyList<string> adapterIds)
    {
        if(Running)return;
        foreach(var item in sessions)item.Session.Changed-=Refresh;
        sessions.Clear();Port=port;AllInterfaces=adapterIds.Count==0;
        var cards=NetworkCards.Read();
        if(!AllInterfaces&&adapterIds.Any(id=>!cards.Any(c=>c.Id==id&&c.Usable)))
        {Status="선택한 서버 카드 중 연결되지 않은 카드가 있습니다. 카드를 확인하세요.";Changed?.Invoke();return;}
        var addresses=AllInterfaces?new List<IPAddress?>{null}:NetworkCards.SelectedAddresses(adapterIds).Select(a=>(IPAddress?)a).ToList();
        if(addresses.Count==0){Status="선택한 카드에 대기할 IP 주소가 없습니다.";Changed?.Invoke();return;}
        foreach(var address in addresses){var s=new ServerSession();s.Changed+=Refresh;sessions.Add((s,address));}
        starting=true;Refresh();
        var tasks=sessions.Select(x=>x.Session.StartAsync(port,x.Address)).ToArray();
        starting=false;Refresh();
        await Task.WhenAll(tasks);
        Refresh();
    }
}
