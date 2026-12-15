// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Net;
using AwesomeAssertions;
using Elastic.SiteSearch.Cli.ContentStack;
using Microsoft.Extensions.Logging.Abstractions;

namespace Elastic.SiteSearch.Tests;

public class ContentStackClientTests
{
	private const string InvalidContentTypeBody =
		"""{"error_message":"Failed to fetch items. Please try again with valid parameters.","error_code":141,"errors":{"content_type_uid":["is not valid."]}}""";

	[Test]
	public async Task InitialSync_UnknownContentType_ThrowsUnknownContentTypeWithBody()
	{
		var client = CreateClient(HttpStatusCode.UnprocessableEntity, InvalidContentTypeBody);

		var act =
			async () => await client.InitialSyncAsync(contentTypeUid: "gone_type", ct: TestContext.Current!.Execution.CancellationToken);

		var ex = (await act.Should().ThrowAsync<UnknownContentTypeException>()).Which;
		ex.Message.Should().Contain("is not valid");
		ex.Message.Should().Contain("content_type_uid");
	}

	[Test]
	public async Task InitialSync_OtherUnprocessable_ThrowsPlainHttpExceptionWithBody()
	{
		var client = CreateClient(HttpStatusCode.UnprocessableEntity, """{"error_message":"Something else","error_code":999}""");

		var act = async () => await client.InitialSyncAsync(ct: TestContext.Current!.Execution.CancellationToken);

		var ex = (await act.Should().ThrowAsync<HttpRequestException>()).Which;
		ex.Should().NotBeOfType<UnknownContentTypeException>();
		ex.Message.Should().Contain("Something else");
		ex.Message.Should().NotContain("secret-token");
	}

	private static ContentStackClient CreateClient(HttpStatusCode status, string body)
	{
		var http = new HttpClient(new StubHandler(status, body));
		var configuration = new ContentStackConfiguration { ApiKey = "key", DeliveryToken = "token" };
		return new ContentStackClient(http, configuration, NullLogger<ContentStackClient>.Instance);
	}

	private sealed class StubHandler(HttpStatusCode status, string body) : HttpMessageHandler
	{
		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
			Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
	}
}
