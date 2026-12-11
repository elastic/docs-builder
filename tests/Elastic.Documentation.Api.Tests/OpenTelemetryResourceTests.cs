// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.Documentation.ServiceDefaults.Telemetry;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using OpenTelemetry;
using OpenTelemetry.Trace;

namespace Elastic.Documentation.Api.Tests;

public class OpenTelemetryResourceTests
{
	private static Dictionary<string, object> ResourceAttributes(Dictionary<string, string?> settings)
	{
		settings["OTEL_EXPORTER_OTLP_ENDPOINT"] = "http://localhost:4317";
		var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = "Testing" });
		_ = builder.Configuration.AddInMemoryCollection(settings);
		_ = builder.AddDocumentationOpenTelemetry(new OtelRegistration("docs-api"));

		using var host = builder.Build();
		var resource = host.Services.GetRequiredService<TracerProvider>().GetResource();
		return resource.Attributes.ToDictionary(a => a.Key, a => a.Value);
	}

	[Test]
	public void UsesTheRegisteredNameAndTheEnvironmentByDefault()
	{
		var attributes = ResourceAttributes(new() { ["ENVIRONMENT"] = "preview" });

		attributes["service.name"].Should().Be("docs-api");
		attributes["deployment.environment"].Should().Be("preview");
	}

	[Test]
	public void StandardVariablesOverrideTheDefaults()
	{
		var attributes = ResourceAttributes(new()
		{
			["ENVIRONMENT"] = "preview",
			["OTEL_SERVICE_NAME"] = "docs-api-custom",
			["OTEL_RESOURCE_ATTRIBUTES"] = "deployment.environment=demo,docs.extra=yes"
		});

		attributes["service.name"].Should().Be("docs-api-custom");
		attributes["deployment.environment"].Should().Be("demo");
		attributes["docs.extra"].Should().Be("yes");
	}
}
