// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Text.Json.Serialization;
using RazorSlices;

namespace Documentation.Fake;

/// <summary>The page at the landing port, rendered with the design-system components: the form of options and one card for each fake site.</summary>
public static class LandingPage
{
	public static async Task<string> RenderAsync(FakeSession session) =>
		await Landing.Create(LandingModel.Of(session)).RenderAsync(cancellationToken: CancellationToken.None);

	/// <summary>Only the cards, which the page swaps in while a rebuild goes on.</summary>
	public static async Task<string> RenderCardsAsync(FakeSession session) =>
		await LandingCards.Create(LandingModel.Of(session)).RenderAsync(cancellationToken: CancellationToken.None);

	public static StatusResponse StatusOf(FakeSession session) =>
		new(session.Building, [.. session.Statuses.Select(s => new SiteStatusResponse(s.Kind, s.State.ToString(), s.ElapsedMs, s.Files))]);
}

/// <summary>What <c>/status</c> answers: whether a rebuild is under way and where each site is.</summary>
public sealed record StatusResponse(bool Building, IReadOnlyList<SiteStatusResponse> Sites);

public sealed record SiteStatusResponse(string Kind, string State, long ElapsedMs, int Files);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(StatusResponse))]
internal sealed partial class FakeJsonContext : JsonSerializerContext;
