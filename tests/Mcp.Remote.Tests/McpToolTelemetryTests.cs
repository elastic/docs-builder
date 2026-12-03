// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Diagnostics;
using AwesomeAssertions;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Mcp.Remote;
using Elastic.Documentation.Mcp.Remote.Telemetry;

namespace Mcp.Remote.Tests;

public class McpToolTelemetryTests
{
	[Test]
	public void ResolveToolName_UsesProfilePlaceholders()
	{
		var template = "find_{scope}related_{resource}";
		var profile = McpServerProfile.Resolve(SystemEnvironmentVariables.Instance.McpServerProfile);
		var expected = template.Replace("{resource}", profile.ResourceNoun, StringComparison.Ordinal).Replace(
			"{scope}",
			profile.ScopePrefix,
			StringComparison.Ordinal
		);

		var resolved = McpToolTelemetry.ResolveToolName(template);

		resolved.Should().Be(expected);
	}

	[Test]
	public void SetPayloadMetadata_SetsArgCountKeysAndStringLengths()
	{
		using var listener = CreateListener();
		using var activity = McpToolTelemetry.StartActivity("test_tool");
		activity.Should().NotBeNull();

		var metadata = McpToolTelemetry.SetPayloadMetadata(
			activity,
			new Dictionary<string, object?> { ["query"] = "cluster setup", ["pageNumber"] = 2, ["topic"] = "observability" }
		);

		metadata.ArgCount.Should().Be(3);
		metadata.ArgKeys.Should().Be("pageNumber,query,topic");

		var tags = activity.TagObjects.ToDictionary(kvp => kvp.Key, kvp => kvp.Value);
		tags["mcp.payload.arg_count"].Should().Be(3);
		tags["mcp.payload.arg_keys"].Should().Be("pageNumber,query,topic");
		tags["mcp.payload.query.length"].Should().Be(13);
		tags["mcp.payload.topic.length"].Should().Be(13);
		tags.ContainsKey("mcp.payload.pageNumber.length").Should().BeFalse();
	}

	[Test]
	public void SetPayloadMetadata_RendersSortedArgumentsSkippingNullsAndTruncatingLongValues()
	{
		var metadata = McpToolTelemetry.SetPayloadMetadata(
			null,
			new Dictionary<string, object?>
			{
				["query"] = "cluster setup",
				["pageNumber"] = 2,
				["productFilter"] = null,
				["topic"] = new string('x', 250)
			}
		);

		metadata.Arguments.Should().Be($"pageNumber=2, query=cluster setup, topic={new string('x', 200)}…");
	}

	[Test]
	public void SetPayloadMetadata_EscapesControlCharactersSoOneCallStaysOneLogLine()
	{
		var metadata = McpToolTelemetry.SetPayloadMetadata(null, new Dictionary<string, object?> { ["query"] = "first\nsecond\r\tthird" });

		metadata.Arguments.Should().Be("query=first\\u000asecond\\u000d\\u0009third");
	}

	[Test]
	public void SetPayloadMetadata_OmitsDocumentUrlFromLoggedArguments()
	{
		var metadata = McpToolTelemetry.SetPayloadMetadata(
			null,
			new Dictionary<string, object?> { ["url"] = "https://user:secret@www.elastic.co/docs/a?token=1", ["query"] = "setup" }
		);

		metadata.Arguments.Should().Be("query=setup");
		metadata.ArgKeys.Should().Be("query,url");
	}

	[Test]
	public void StartActivity_UsesInternalKind()
	{
		using var listener = CreateListener();
		using var activity = McpToolTelemetry.StartActivity("test_tool");

		activity.Should().NotBeNull();
		activity.Kind.Should().Be(ActivityKind.Internal);
	}

	[Test]
	public void MarkSuccess_SetsSuccessTagAndOkStatus()
	{
		using var listener = CreateListener();
		using var activity = McpToolTelemetry.StartActivity("test_tool");
		activity.Should().NotBeNull();

		McpToolTelemetry.MarkSuccess(activity);

		var tags = activity.TagObjects.ToDictionary(kvp => kvp.Key, kvp => kvp.Value);
		tags["mcp.call.success"].Should().Be(true);
		activity.Status.Should().Be(ActivityStatusCode.Ok);
	}

	[Test]
	public void MarkFailure_SetsFailureTagsAndErrorStatus()
	{
		using var listener = CreateListener();
		using var activity = McpToolTelemetry.StartActivity("test_tool");
		activity.Should().NotBeNull();

		var error = new InvalidOperationException("gateway failed");
		McpToolTelemetry.MarkFailure(activity, error);

		var tags = activity.TagObjects.ToDictionary(kvp => kvp.Key, kvp => kvp.Value);
		tags["mcp.call.success"].Should().Be(false);
		tags["mcp.call.error_type"].Should().Be(typeof(InvalidOperationException).FullName);
		tags["error.message"].Should().Be("gateway failed");
		activity.Status.Should().Be(ActivityStatusCode.Error);
		activity.StatusDescription.Should().Be("gateway failed");
	}

	[Test]
	public void MarkCancelled_SetsCancelledTagAndErrorStatus()
	{
		using var listener = CreateListener();
		using var activity = McpToolTelemetry.StartActivity("test_tool");
		activity.Should().NotBeNull();

		McpToolTelemetry.MarkCancelled(activity);

		var tags = activity.TagObjects.ToDictionary(kvp => kvp.Key, kvp => kvp.Value);
		tags["mcp.call.success"].Should().Be(false);
		tags["mcp.call.cancelled"].Should().Be(true);
		activity.Status.Should().Be(ActivityStatusCode.Error);
		activity.StatusDescription.Should().Be("cancelled");
	}

	private static ActivityListener CreateListener()
	{
		static ActivitySamplingResult SampleAll(ref ActivityCreationOptions<ActivityContext> _) =>
			ActivitySamplingResult.AllDataAndRecorded;

		var listener = new ActivityListener
		{
			ShouldListenTo = source => source.Name == "Elastic.Documentation.Api.McpTools",
			Sample = SampleAll
		};

		ActivitySource.AddActivityListener(listener);
		return listener;
	}
}
