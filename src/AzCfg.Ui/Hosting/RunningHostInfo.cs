namespace AzCfg.Ui.Hosting;

/// <summary>The running UI host as <c>&lt;state root&gt;/ui/host.json</c> records it: process id, loopback address and login token.</summary>
public sealed record RunningHostInfo(int Pid, string Address, string Token);
