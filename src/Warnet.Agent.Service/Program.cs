// Warnet.Agent.Service: the Windows Service on a customer PC (TRD TD-04).
// - keeps the connection to the server (SignalR) + heartbeat every 5 s
// - talks to the lock screen (Warnet.Agent.UI --kiosk) over the named pipe \\.\pipe\warnet-agent
// - starts the lock screen in the logged-in user's session, and starts it again if it closes
// - closes Task Manager whenever it is opened
//
// Installed ONLY on a customer PC / inside Windows Sandbox (tools/sandbox/setup-in-sandbox.ps1), never on the dev laptop.
// Command line:  Warnet.Agent.Service.exe --pc 3 --server http://172.x.x.1:5000 --ui C:\Warnet\ui\Warnet.Agent.UI.exe --log C:\WarnetLogs
using Warnet.Agent.Service;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddWindowsService(o => o.ServiceName = "WarnetAgent");
builder.Services.AddSingleton<ServerLink>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<ServerLink>());
builder.Services.AddHostedService<PipeServer>();
builder.Services.AddHostedService<UiLauncher>();
builder.Services.AddHostedService<TaskManagerBlocker>();

FileLog.Folder = builder.Configuration["log"];
FileLog.Write($"Start. PC {builder.Configuration["pc"]}, server {builder.Configuration["server"]}");

builder.Build().Run();
