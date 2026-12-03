using Switchboard.Api;

SwitchboardServer.Create(args).Run();

// Public so the API tests can use WebApplicationFactory<Program>.
public partial class Program;
