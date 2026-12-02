var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

app.MapGet("/api/health", () => TypedResults.Ok(new { status = "ok" }));

app.Run();

// Public so the API tests can use WebApplicationFactory<Program>.
public partial class Program;
