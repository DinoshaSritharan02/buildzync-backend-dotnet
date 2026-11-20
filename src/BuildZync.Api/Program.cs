using BuildZync.Api;
using BuildZync.Application.DependencyInjection;
using BuildZync.Infrastructure.DependencyInjection;
using BuildZync.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.AddBuildZyncApplication();
builder.Services.AddBuildZyncPersistence(
    BuildZyncConnection.Require(builder.Configuration.GetConnectionString(BuildZyncConnection.Name)));

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.MapBuildZyncHealth();
app.UseHttpsRedirection();
app.Run();

public partial class Program;
