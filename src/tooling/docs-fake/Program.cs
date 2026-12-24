// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Documentation.Fake;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Nullean.Argh.Hosting;

var builder = Host.CreateApplicationBuilder(args);
_ = builder.Logging.SetMinimumLevel(LogLevel.Information);

builder.Services.AddSingleton<FakeCommands>();
builder.Services.AddArgh(args, app =>
{
	_ = app.UseCliDescription(
		"docs-fake: fake documentation worlds built in memory, to browse and to test against. Run with no command to serve them all."
	);
	_ = app.MapAndRootAlias<FakeCommands>();
});

using var host = builder.Build();
await host.RunAsync();
