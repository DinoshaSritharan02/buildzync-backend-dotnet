using BuildZync.Api;
using BuildZync.Api.Endpoints.ActiveProject;
using BuildZync.Api.Endpoints.AdminGovernance;
using BuildZync.Application.DependencyInjection;
using BuildZync.Infrastructure.DependencyInjection;
using BuildZync.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.AddBuildZyncApplication();
builder.Services.AddBuildZyncPersistence(
    BuildZyncConnection.Require(builder.Configuration.GetConnectionString(BuildZyncConnection.Name)));
builder.Services.AddDev2ActiveAndAdminSkeletons();

// Synthetic fixtures are opt-in and blocked in Production (M0-10 safety).
var enableSyntheticFixtures = builder.Configuration.GetValue(
    "BuildZync:EnableSyntheticFixtures",
    false);
builder.Services.AddDev2SyntheticActiveFixtures(builder.Environment, enableSyntheticFixtures);

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.MapBuildZyncHealth();
app.MapActiveProjectSkeletonEndpoints();
app.MapAdminGovernanceSkeletonEndpoints();
app.UseHttpsRedirection();

app.Run();

public partial class Program;
