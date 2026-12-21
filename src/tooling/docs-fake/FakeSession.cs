// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

namespace Documentation.Fake;

/// <summary>The fake sites of the current options, rebuilt when the options change. Each site is served on its own port.</summary>
public sealed class FakeSession(int basePort) : IDisposable
{
	private readonly SemaphoreSlim _building = new(1, 1);
	private volatile IReadOnlyDictionary<string, FakeSite> _sites = new Dictionary<string, FakeSite>();

	public FakeOptions Options { get; private set; } = FakeOptions.Default;

	public int BasePort => basePort;

	/// <summary>The port of a site: the assembler, codex, isolated site and changelog CDN follow the landing page.</summary>
	public int PortOf(string kind) => basePort + 1 + Array.IndexOf(FakeSites.Kinds, kind);

	public void Dispose() => _building.Dispose();

	public FakeSite? SiteOf(string kind) => _sites.TryGetValue(kind, out var site) ? site : null;

	public async Task RebuildAsync(FakeOptions options, Cancel ct)
	{
		await _building.WaitAsync(ct);
		try
		{
			var built = new Dictionary<string, FakeSite>();
			foreach (var kind in FakeSites.Kinds)
				built[kind] = await BuildOneAsync(kind, options, ct);
			Options = options;
			_sites = built;
		}
		finally
		{
			_ = _building.Release();
		}
	}

	/// <summary>A site that fails to build is still served, empty, with the reason, so the landing page can show it.</summary>
	private static async Task<FakeSite> BuildOneAsync(string kind, FakeOptions options, Cancel ct)
	{
		try
		{
			return await FakeSites.BuildAsync(kind, options, ct);
		}
		catch (Exception e) when (e is InvalidOperationException or IOException)
		{
			return new FakeSite
			{
				Kind = kind,
				Description = "The build failed.",
				StartPath = "/",
				Files = [],
				Errors = [e.Message],
				Read = _ => null
			};
		}
	}
}
