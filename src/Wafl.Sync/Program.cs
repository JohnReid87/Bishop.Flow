using Wafl.Sync;

WebApplication app = SyncServer.Build(args);
app.Run();

/// <summary>The entry point, public so the tests can host the server.</summary>
public partial class Program;
