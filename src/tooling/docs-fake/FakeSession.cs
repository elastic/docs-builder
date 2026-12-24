// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Diagnostics;

namespace Documentation.Fake;

/// <summary>Where a fake site is in a rebuild.</summary>
public enum SiteState
{
	Queued,
	Building,
	Built,
	Failed
}

/// <summary>A site's place in the current rebuild, as the landing page shows it.</summary>
public sealed record SiteStatus(string Kind, SiteState State, long ElapsedMs, int Files);

/// <summary>
/// The fake sites of the current options, rebuilt in the background when the options change. Each site is served on its own port
/// and keeps the previous build until its new one is ready; a rebuild that starts while another runs replaces it.
/// </summary>
public sealed class FakeSession(int basePort) : IDisposable
{
	private readonly Lock _gate = new();
	private readonly Dictionary<string, FakeSite> _sites = [];
	private readonly Dictionary<string, (SiteState State, long Started, long Elapsed)> _states = [];
	private CancellationTokenSource? _running;
	private Task _lastRun = Task.CompletedTask;

	public FakeOptions Options { get; private set; } = FakeOptions.Default;

	public int BasePort => basePort;

	/// <summary>Whether a rebuild is under way: some site is queued or being built.</summary>
	public bool Building
	{
		get
		{
			lock (_gate)
				return _states.Values.Any(s => s.State is SiteState.Queued or SiteState.Building);
		}
	}

	/// <summary>The port of a site: the assembler, codex, isolated site and changelog CDN follow the landing page.</summary>
	public int PortOf(string kind) => basePort + 1 + Array.IndexOf(FakeSites.Kinds, kind);

	public IReadOnlyList<SiteStatus> Statuses
	{
		get
		{
			lock (_gate)
				return [
					.. FakeSites.Kinds.Select(kind =>
					{
						var (state, started, elapsed) = _states.GetValueOrDefault(kind, (SiteState.Queued, 0L, 0L));
						var ms = state == SiteState.Building ? (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds : elapsed;
						return new SiteStatus(kind, state, ms, _sites.TryGetValue(kind, out var site) ? site.Files.Count : 0);
					})
				];
		}
	}

	public FakeSite? SiteOf(string kind)
	{
		lock (_gate)
			return _sites.GetValueOrDefault(kind);
	}

	public void Dispose()
	{
		lock (_gate)
		{
			_running?.Cancel();
			foreach (var site in _sites.Values)
				site.Dispose();
			_sites.Clear();
		}
	}

	/// <summary>Starts a rebuild in the background and returns the task that ends with it. A rebuild under way is cancelled.</summary>
	public Task StartRebuild(FakeOptions options)
	{
		CancellationTokenSource run;
		lock (_gate)
		{
			_running?.Cancel();
			run = _running = new CancellationTokenSource();
			Options = options;
			foreach (var kind in FakeSites.Kinds)
				_states[kind] = (SiteState.Queued, 0, 0);
			_lastRun = RunAsync(options, run);
			return _lastRun;
		}
	}

	/// <summary>Rebuilds and waits for the end.</summary>
	public async Task RebuildAsync(FakeOptions options, Cancel ct) => await StartRebuild(options).WaitAsync(ct);

	private async Task RunAsync(FakeOptions options, CancellationTokenSource run)
	{
		// the build starts after the lock is released, and a rebuild that replaced this one leaves its states alone
		await Task.Yield();
		foreach (var kind in FakeSites.Kinds)
		{
			if (run.IsCancellationRequested)
				return;
			var started = Stopwatch.GetTimestamp();
			Update(run, kind, (SiteState.Building, started, 0));
			var (site, failed) = await BuildOneAsync(kind, options, run.Token);
			if (site is null)
				return;
			lock (_gate)
			{
				if (run.IsCancellationRequested)
					return;
				if (_sites.TryGetValue(kind, out var previous))
					previous.Dispose();
				_sites[kind] = site;
				_states[kind] =
					(failed ? SiteState.Failed : SiteState.Built, started, (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds);
			}
		}
	}

	private void Update(CancellationTokenSource run, string kind, (SiteState, long, long) state)
	{
		lock (_gate)
			if (!run.IsCancellationRequested)
				_states[kind] = state;
	}

	/// <summary>A site that fails to build is still served, empty, with the reason, so the landing page can show it.</summary>
	private static async Task<(FakeSite? Site, bool Failed)> BuildOneAsync(string kind, FakeOptions options, Cancel ct)
	{
		try
		{
			return (await FakeSites.BuildAsync(kind, options, FakeSites.StoreFor(options, false), ct), false);
		}
		catch (OperationCanceledException)
		{
			return (null, false);
		}
		catch (Exception e) when (e is InvalidOperationException or IOException)
		{
			return (new FakeSite
			{
				Kind = kind,
				Description = "The build failed.",
				StartPath = "/",
				Files = [],
				Errors = [e.Message],
				Read = _ => null
			}, true);
		}
	}
}
