// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Globalization;

namespace Documentation.Fake;

/// <summary>One card of the landing page: a fake site and where its build is.</summary>
public sealed record LandingCard(
	string Kind,
	string Description,
	string Href,
	SiteState State,
	long ElapsedMs,
	int Files,
	int Port,
	IReadOnlyList<string> Errors
)
{
	public string StatusText => State switch
	{
		SiteState.Queued => "Queued",
		SiteState.Building => $"Building, {Seconds}",
		SiteState.Failed => $"Failed after {Seconds}",
		_ => $"Built in {Seconds}, {Files.ToString("N0", CultureInfo.InvariantCulture)} files, port {Port}"
	};

	private string Seconds => (ElapsedMs / 1000d).ToString("0.0", CultureInfo.InvariantCulture) + " s";
}

/// <summary>What the landing page shows: the options of the form, the cards and how far the rebuild is.</summary>
public sealed record LandingModel(FakeOptions Options, IReadOnlyList<LandingCard> Cards, bool Building)
{
	public int Done => Cards.Count(c => c.State is SiteState.Built or SiteState.Failed);

	public static LandingModel Of(FakeSession session) =>
		new(
			session.Options,
			[
				.. session.Statuses.Select(status =>
				{
					var site = session.SiteOf(status.Kind);
					return new LandingCard(
						status.Kind,
						site?.Description ?? "Waiting for its first build.",
						site is null ? "#" : $"http://localhost:{session.PortOf(status.Kind)}{site.StartPath}",
						status.State,
						status.ElapsedMs,
						status.Files,
						session.PortOf(status.Kind),
						site?.Errors ?? []
					);
				})
			],
			session.Building
		);
}
