// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.Documentation.Api.Adapters.AskAi;
using Elastic.Documentation.Api.AskAi;
using Elastic.Documentation.Api.Tests.Fixtures;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace Elastic.Documentation.Api.Tests;

public class AskAiServicesTests
{
	[Test]
	public async Task Services_ResolveAgentBuilder()
	{
		using var factory = new ApiWebApplicationFactory().WithWebHostBuilder(builder =>
		{
			_ = builder.UseSetting("DOCUMENTATION_KIBANA_URL", "https://kibana.example.com");
			_ = builder.UseSetting("DOCUMENTATION_KIBANA_APIKEY", "test-key");
		});
		using var scope = factory.Services.CreateScope();

		_ = scope.ServiceProvider.GetRequiredService<IAskAiService>().Should().BeOfType<AgentBuilderAskAiGateway>();
		_ = scope.ServiceProvider.GetRequiredService<IStreamTransformer>().Should().BeOfType<AgentBuilderStreamTransformer>();
	}
}
