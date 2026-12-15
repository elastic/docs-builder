// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AwesomeAssertions;
using Elastic.Documentation.Api.PageFeedback;
using Elastic.Documentation.Api.Tests.Fixtures;
using FakeItEasy;
using Nullean.Snapshots;
using Nullean.Snapshots.Http;
using Nullean.Snapshots.Json;
using Nullean.Snapshots.TUnit;

namespace Elastic.Documentation.Api.Tests;

// The tests share one host and install their own feedback service on it, so they run one after another.
[NotInParallel(nameof(PageFeedbackEndpointTests))]
public partial class PageFeedbackEndpointTests
{
	private static readonly SwappableService<IPageFeedbackService> FeedbackService = new();

	private static readonly Lazy<ApiWebApplicationFactory> SharedFactory = new(
		() => ApiWebApplicationFactory.WithMockedServices(
			replacements => replacements.Replace<IPageFeedbackService>(_ => FeedbackService.Current)
		)
	);

	[After(Class)]
	public static void DisposeSharedFactory()
	{
		if (SharedFactory.IsValueCreated)
			SharedFactory.Value.Dispose();
	}

	[GeneratedRegex("\"traceId\": \"[^\"]+\"")]
	private static partial Regex TraceId();

	// Each record is stored under the hash of this id and "/docs/test-page", which the snapshots spell out.
	private static readonly Guid PathId = Guid.Parse("00000000-0000-4000-8000-000000000001");

	private static HttpClient CreateClient(IPageFeedbackService feedbackService)
	{
		FeedbackService.Current = feedbackService;
		return SharedFactory.Value.CreateClient();
	}

	// The requests and the responses they must get are in http/page-feedback.http. The service accepts everything, so
	// what the file shows is the endpoint's own validation and status codes.
	[Test]
	[HttpFiles("http")]
	public async Task Run(SnapshotFile file)
	{
		var feedbackService = A.Fake<IPageFeedbackService>();
		A.CallTo(() => feedbackService.UpsertFeedbackAsync(A<PageFeedbackRecord>._, A<CancellationToken>._)).Returns(Task.FromResult(true));
		using var client = CreateClient(feedbackService);

		await HttpFileTest.RunAsync(
			file,
			new HttpFileSnapshotOptions { Client = client },
			// Every problem carries the request's trace id, which differs on each run.
			new SnapshotOptions().Scrub(text => TraceId().Replace(text, "\"traceId\": \"{trace-id}\"")),
			cancellationToken: TestContext.Current!.Execution.CancellationToken
		);
	}

	[Test]
	public async Task Put_ValidFeedback_IgnoresEuidCookie()
	{
		var recorded = await PutAndCaptureAsync(PathId, ValidPayload, request => request.Headers.Add("Cookie", "euid=test-euid"));

		recorded.Should().MatchInlineJsonSnapshot(
			"""
			{
			  "FeedbackId": "rDZS_lznmAT6j-Gk0qLaB8ADoeKqZpWS5qRK83JA1lA",
			  "PageUrl": "/docs/test-page",
			  "PageTitle": "Test page",
			  "Reaction": "thumbsUp",
			  "Reasons": [
			    "accurate"
			  ],
			  "ReasonSetVersion": 2,
			  "Comment": "Useful page"
			}
			"""
		);
	}

	[Test]
	public async Task Put_InvalidFeedback_NamesTheFieldsWithoutEchoingTheirValues()
	{
		var feedbackService = A.Fake<IPageFeedbackService>();
		using var client = CreateClient(feedbackService);
		const string payload = /*lang=json,strict*/
			"""
			{
				"pageUrl": "/<script>alert(1)</script> forged",
				"pageTitle": "Test page",
				"reaction": "thumbsUp"
			}
			""";
		using var request = CreateRequest(PathId, payload);

		using var response = await client.SendAsync(request, TestContext.Current!.Execution.CancellationToken);
		var body = await response.Content.ReadAsStringAsync(TestContext.Current.Execution.CancellationToken);

		response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
		using var json = JsonDocument.Parse(body);
		json.RootElement.GetProperty("errors").EnumerateObject().Select(p => p.Name).Should().Equal("pageUrl");
		body.Should().NotContain("script").And.NotContain("forged");
		A.CallTo(feedbackService).MustNotHaveHappened();
	}

	[Test]
	public async Task Put_ReactionOnly_RecordsFeedbackWithoutDetails()
	{
		const string payload = /*lang=json,strict*/
			"""
			{
				"pageUrl": "/docs/test-page",
				"pageTitle": "Test page",
				"reaction": "thumbsDown"
			}
			""";

		var recorded = await PutAndCaptureAsync(PathId, payload);

		recorded.Should().MatchInlineJsonSnapshot(
			"""
			{
			  "FeedbackId": "rDZS_lznmAT6j-Gk0qLaB8ADoeKqZpWS5qRK83JA1lA",
			  "PageUrl": "/docs/test-page",
			  "PageTitle": "Test page",
			  "Reaction": "thumbsDown",
			  "Reasons": null,
			  "ReasonSetVersion": null,
			  "Comment": null
			}
			"""
		);
	}

	[Test]
	public async Task Put_MultipleReasons_RecordsAllReasons()
	{
		const string payload = /*lang=json,strict*/
			"""
			{
				"pageUrl": "/docs/test-page",
				"pageTitle": "Test page",
				"reaction": "thumbsDown",
				"reasons": ["inaccurate", "outOfDate"],
				"reasonSetVersion": 2
			}
			""";

		var recorded = await PutAndCaptureAsync(PathId, payload);

		recorded.Should().MatchInlineJsonSnapshot(
			"""
			{
			  "FeedbackId": "rDZS_lznmAT6j-Gk0qLaB8ADoeKqZpWS5qRK83JA1lA",
			  "PageUrl": "/docs/test-page",
			  "PageTitle": "Test page",
			  "Reaction": "thumbsDown",
			  "Reasons": [
			    "inaccurate",
			    "outOfDate"
			  ],
			  "ReasonSetVersion": 2,
			  "Comment": null
			}
			"""
		);
	}

	[Test]
	public async Task Put_CommentExceedsLimit_ReturnsBadRequest()
	{
		var feedbackService = A.Fake<IPageFeedbackService>();
		using var client = CreateClient(feedbackService);
		var payload =
			$$"""
			{
				"pageUrl": "/docs/test-page",
				"pageTitle": "Test page",
				"reaction": "thumbsDown",
				"reasons": ["inaccurate"],
				"reasonSetVersion": 2,
				"comment": "{{new string('x', 2001)}}"
			}
			""";
		using var request = CreateRequest(Guid.NewGuid(), payload);

		using var response = await client.SendAsync(request, TestContext.Current!.Execution.CancellationToken);

		response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
		A.CallTo(() => feedbackService.UpsertFeedbackAsync(A<PageFeedbackRecord>._, A<CancellationToken>._)).MustNotHaveHappened();
		var body = JsonElement.Parse(await response.Content.ReadAsStringAsync(TestContext.Current!.Execution.CancellationToken));
		body.GetProperty("type").GetString().Should().Be(ApiProblems.TypeUri("invalid-arguments"));
	}

	[Test]
	[Arguments(
	/*lang=json,strict*/
	"""
		{
			"pageUrl": "/docs/test-page",
			"pageTitle": "Test page",
			"reaction": "thumbsUp",
			"reasons": ["inaccurate"],
			"reasonSetVersion": 2
		}
		""")]
	[Arguments(
	/*lang=json,strict*/
	"""
		{
			"pageUrl": "/docs/test-page",
			"pageTitle": "Test page"
		}
		""")]
	[Arguments(
	/*lang=json,strict*/
	"""
		{
			"pageUrl": "/docs/test-page",
			"pageTitle": "Test page",
			"reaction": "thumbsDown",
			"comment": "Missing a required reason"
		}
		""")]
	[Arguments(
	/*lang=json,strict*/
	"""
		{
			"pageUrl": "/docs/test-page",
			"pageTitle": "Test page",
			"reaction": "thumbsDown",
			"reasons": ["inaccurate"]
		}
		""")]
	public async Task Put_InvalidFeedback_ReturnsBadRequest(string payload)
	{
		var feedbackService = A.Fake<IPageFeedbackService>();
		using var client = CreateClient(feedbackService);
		using var request = CreateRequest(Guid.NewGuid(), payload);

		using var response = await client.SendAsync(request, TestContext.Current!.Execution.CancellationToken);

		response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
		A.CallTo(() => feedbackService.UpsertFeedbackAsync(A<PageFeedbackRecord>._, A<CancellationToken>._)).MustNotHaveHappened();
		var body = JsonElement.Parse(await response.Content.ReadAsStringAsync(TestContext.Current!.Execution.CancellationToken));
		body.GetProperty("type").GetString().Should().Be(ApiProblems.TypeUri("invalid-arguments"));
	}

	[Test]
	public async Task Put_PersistenceFails_ReturnsServiceUnavailable()
	{
		var feedbackService = A.Fake<IPageFeedbackService>();
		A.CallTo(() => feedbackService.UpsertFeedbackAsync(A<PageFeedbackRecord>._, A<CancellationToken>._)).Returns(
			Task.FromResult(false)
		);
		using var client = CreateClient(feedbackService);
		using var request = CreateRequest(Guid.NewGuid(), ValidPayload);

		using var response = await client.SendAsync(request, TestContext.Current!.Execution.CancellationToken);

		response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
		var body = JsonElement.Parse(await response.Content.ReadAsStringAsync(TestContext.Current!.Execution.CancellationToken));
		body.GetProperty("type").GetString().Should().Be(ApiProblems.TypeUri("feedback-unavailable"));
	}

	[Test]
	public async Task Delete_Feedback_ReturnsMethodNotAllowed()
	{
		var feedbackService = A.Fake<IPageFeedbackService>();
		using var client = CreateClient(feedbackService);

		using var response = await client.DeleteAsync(
			$"/docs/_api/v1/page-feedback/{Guid.NewGuid()}",
			TestContext.Current!.Execution.CancellationToken
		);

		response.StatusCode.Should().Be(HttpStatusCode.MethodNotAllowed);
		A.CallTo(() => feedbackService.UpsertFeedbackAsync(A<PageFeedbackRecord>._, A<CancellationToken>._)).MustNotHaveHappened();
	}

	[Test]
	public async Task Put_WithoutFeedbackKey_DerivesTheIdFromThePathId()
	{
		var pathId = Guid.NewGuid();

		var recorded = await PutAndCaptureAsync(pathId, ValidPayload);

		recorded.FeedbackId.Should().Be(PageFeedbackRecord.IdForPathId(pathId, "/docs/test-page"));
	}

	[Test]
	public async Task Put_WithFeedbackKey_DerivesTheIdFromTheKeyWhateverThePathId()
	{
		var key = Guid.NewGuid();
		var payload = ValidPayload.Replace("\"pageUrl\"", $"\"feedbackKey\": \"{key}\", \"pageUrl\"", StringComparison.Ordinal);

		var first = await PutAndCaptureAsync(Guid.NewGuid(), payload);
		var second = await PutAndCaptureAsync(Guid.NewGuid(), payload);

		first.FeedbackId.Should().Be(PageFeedbackRecord.IdForKey(key, "/docs/test-page"));
		second.FeedbackId.Should().Be(first.FeedbackId);
	}

	[Test]
	public async Task Put_PathIdSentAsFeedbackKey_DoesNotReachTheRecordStoredUnderThePathId()
	{
		var pathId = Guid.NewGuid();
		var asKey = ValidPayload.Replace("\"pageUrl\"", $"\"feedbackKey\": \"{pathId}\", \"pageUrl\"", StringComparison.Ordinal);

		var keyless = await PutAndCaptureAsync(pathId, ValidPayload);
		var keyed = await PutAndCaptureAsync(Guid.NewGuid(), asKey);

		keyed.FeedbackId.Should().NotBe(keyless.FeedbackId);
	}

	private static async Task<PageFeedbackRecord> PutAndCaptureAsync(
		Guid pathId,
		string payload,
		Action<HttpRequestMessage>? configure = null
	)
	{
		var feedbackService = A.Fake<IPageFeedbackService>();
		PageFeedbackRecord? recorded = null;
		A
			.CallTo(() => feedbackService.UpsertFeedbackAsync(A<PageFeedbackRecord>._, A<CancellationToken>._))
			.Invokes((PageFeedbackRecord record, CancellationToken _) => recorded = record)
			.Returns(Task.FromResult(true));
		using var client = CreateClient(feedbackService);
		using var request = CreateRequest(pathId, payload);
		configure?.Invoke(request);

		using var response = await client.SendAsync(request, TestContext.Current!.Execution.CancellationToken);

		response.StatusCode.Should().Be(HttpStatusCode.NoContent);
		return recorded!;
	}

	private const string ValidPayload = /*lang=json,strict*/
		"""
		{
			"pageUrl": "/docs/test-page",
			"pageTitle": "Test page",
			"reaction": "thumbsUp",
			"reasons": ["accurate"],
			"reasonSetVersion": 2,
			"comment": " Useful page "
		}
		""";

	private static HttpRequestMessage CreateRequest(Guid feedbackId, string payload) =>
		new(HttpMethod.Put, $"/docs/_api/v1/page-feedback/{feedbackId}")
		{
			Content = new StringContent(payload, Encoding.UTF8, "application/json")
		};
}
