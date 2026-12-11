// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Documentation;
using Elastic.Documentation.Api;
using Elastic.Documentation.Api.OpenTelemetry;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Configuration.Assembler;
using Elastic.Documentation.Search;
using Elastic.Documentation.Configuration.Loading;
using Elastic.Documentation.Publishing;
using Elastic.Documentation.Search.Common;
using Elastic.Documentation.ServiceDefaults;
using Elastic.Documentation.ServiceDefaults.Telemetry;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;

try
{
	var environment = Environment.GetEnvironmentVariable("ENVIRONMENT");
	Console.WriteLine($"Docs Environment: {environment}");

	var builder = WebApplication
		.CreateSlimBuilder(args)
		.AddDocumentationServiceDefaults((s, p) =>
		{
			_ = s.AddSingleton(AssemblyLoader.Create(p));
		})
		.AddDocumentationOpenTelemetry(new OtelRegistration("docs-api") { Tracing = (_, t) => t.AddDocsApiTracing(), })
		.HealthCheckBuilderExtensions();

	// Only hardcode port 8080 when not running under orchestration.
	// Use builder.Configuration so both ASPNETCORE_* and DOTNET_* prefix variants are covered.
	if (
		string.IsNullOrEmpty(builder.Configuration["HTTP_PORTS"])
		&& string.IsNullOrEmpty(builder.Configuration["HTTPS_PORTS"])
		&& string.IsNullOrEmpty(builder.Configuration["URLS"])
	)
	{
		_ = builder.WebHost.ConfigureKestrel(serverOptions =>
		{
			serverOptions.ListenAnyIP(8080);
		});
	}

	// An instance of an environment keeps its own state: it does not use the cache table or the feedback indices of the
	// environment, which is what a name the API does not know (dev) gets.
	var instance = DocsInstance.Parse(Environment.GetEnvironmentVariable(DocsInstance.Variable));
	builder.Services.AddElasticDocsApiServices(instance is null ? environment : "dev");
	var app = builder.Build();

	var logger = app.Services.GetRequiredService<ILogger<Program>>();

	LogElasticsearchConfiguration(app, logger);

	var lifetime = app.Services.GetRequiredService<IHostApplicationLifetime>();
	_ = lifetime.ApplicationStarted.Register(() => logger.LogInformation("Application started"));
	_ = lifetime.ApplicationStopping.Register(() => logger.LogWarning("Application is shutting down"));
	_ = lifetime.ApplicationStopped.Register(() => logger.LogWarning("Application has stopped"));

	_ = app.Environment.IsDevelopment()
		? app.UseDeveloperExceptionPage()
		: app.UseExceptionHandler(new ExceptionHandlerOptions
		{
			// No handler: with AddProblemDetails the middleware writes the problem, typed by ApiProblems.Customize.
			StatusCodeSelector = ApiProblems.StatusCodeFor,
			// A parameter that does not bind is the client's mistake, not an error worth logging.
			SuppressDiagnosticsCallback = context => context.Exception is BadHttpRequestException
		});

	// Some binding failures, such as a number that does not parse, end in an empty 400 instead of throwing;
	// with AddProblemDetails, status code pages give every bodyless error a problem body like the rest.
	_ = app.UseStatusCodePages();

	var api = app.MapGroup(SystemEnvironmentVariables.Instance.ApiPrefix);

	_ = api.MapHealthChecks("/health");
	_ = api.MapHealthChecks("/alive", new HealthCheckOptions { Predicate = r => r.Tags.Contains("live") });

	var v1 = api.MapGroup("/v1");

	v1.MapElasticDocsApiEndpoints();
	_ = v1.MapOpenApi("/openapi.json");
	Console.WriteLine("API endpoints mapped");

	Console.WriteLine("Application startup completed successfully");
	app.Run();
}
catch (Exception ex)
{
	Console.WriteLine($"FATAL ERROR: {ex}");
	Console.WriteLine($"Exception type: {ex.GetType().FullName}");
	Console.WriteLine($"Message: {ex.Message}");
	if (ex.InnerException != null)
		Console.WriteLine($"Inner exception: {ex.InnerException.GetType().FullName}: {ex.InnerException.Message}");
	Console.WriteLine($"Stack trace: {ex.StackTrace}");
	throw;
}

static void LogElasticsearchConfiguration(WebApplication app, ILogger logger)
{
	try
	{
		var clientAccessor = app.Services.GetService<ElasticsearchClientAccessor>();
		if (clientAccessor is not null)
		{
			logger.LogInformation(
				"Elasticsearch configuration - Url: {Url}, SearchIndex: {SearchIndex}",
				clientAccessor.Endpoint.Uri,
				clientAccessor.SearchIndex
			);
		}
		else
			logger.LogWarning("ElasticsearchClientAccessor could not be resolved from DI");
	}
	catch (Exception ex)
	{
		logger.LogError(ex, "Failed to resolve Elasticsearch configuration");
	}
}

// Make the Program class accessible for integration testing
#pragma warning disable ASP0027
public partial class Program
{
}
#pragma warning restore ASP0027
