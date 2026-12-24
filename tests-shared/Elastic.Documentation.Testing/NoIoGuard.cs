// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

namespace Elastic.Documentation.Testing;

/// <summary>What a run did outside the injected seams: the hosts it tried to reach and the real folders it wrote to.</summary>
public sealed record NoIoReport(IReadOnlyList<string> Connections, IReadOnlyList<string> NewFiles)
{
	public bool IsClean => Connections.Count == 0 && NewFiles.Count == 0;

	public override string ToString() =>
		IsClean
			? "no network connection and no new file"
			: $"connections: [{string.Join(", ", Connections)}], new files: [{string.Join(", ", NewFiles)}]";
}

/// <summary>
/// Runs code and reports every host a real HTTP request went to past the handlers a test injected, and every file written to the
/// real temp folder or application data folder. Requests are seen twice over: the runtime's HTTP activity names every request a
/// real handler sends, including one from a client built long before, and the process-wide default proxy points at a listener that
/// only counts, so a client built after this starts is caught even where activity is off. A request an injected fake handler
/// answers is not IO and is not reported. The guard shows IO that exists and cannot prove its absence: a raw socket is not seen,
/// and <c>config-runtime</c> below the application data folder is left out, because every <c>docs-builder</c> process on the machine
/// writes there, not only the one under test.
/// Run the tests that use it with <c>[NotInParallel]</c>: the proxy and the temp folder are process-wide.
/// </summary>
public static class NoIoGuard
{
	public static async Task<NoIoReport> RunAsync(Func<Task> work)
	{
		var temp = Path.Join(Path.GetTempPath(), $"no-io-guard-{Guid.NewGuid():N}");
		_ = Directory.CreateDirectory(temp);
		var appData = Path.Join(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "elastic", "docs-builder");
		var appDataBefore = ListOf(appData);

		var listener = new TcpListener(IPAddress.Loopback, 0);
		listener.Start();
		var connections = new ConcurrentQueue<string>();
		using var activities = new ActivityListener
		{
			ShouldListenTo = source => source.Name == "System.Net.Http",
			Sample = (ref _) => ActivitySamplingResult.AllData,
			ActivityStopped = activity => connections.Enqueue(HostOfTags(activity))
		};
		ActivitySource.AddActivityListener(activities);
		using var stop = new CancellationTokenSource();
		var accepting = AcceptAsync(listener, connections, stop.Token);

		var previousProxy = HttpClient.DefaultProxy;
		// Windows resolves the temp folder from TMP before TEMP, so both move together
		string[] tempVariables = OperatingSystem.IsWindows() ? ["TMP", "TEMP"] : ["TMPDIR"];
		var previousTemp = tempVariables.Select(Environment.GetEnvironmentVariable).ToArray();
		try
		{
			HttpClient.DefaultProxy = new WebProxy($"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}");
			foreach (var variable in tempVariables)
				Environment.SetEnvironmentVariable(variable, temp);
			await work();
		}
		finally
		{
			for (var i = 0; i < tempVariables.Length; i++)
				Environment.SetEnvironmentVariable(tempVariables[i], previousTemp[i]);
			HttpClient.DefaultProxy = previousProxy;
			await stop.CancelAsync();
			listener.Stop();
			await accepting;
		}

		var newFiles = ListOf(temp)
			.Select(f => $"temp/{f}")
			.Concat(
				ListOf(appData)
					.Except(appDataBefore)
					.Where(f => !f.StartsWith("config-runtime/", StringComparison.Ordinal))
					.Select(f => $"app-data/{f}")
			)
			.ToArray();
		Directory.Delete(temp, true);
		return new NoIoReport(
			[.. connections.Where(h => h.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)],
			newFiles
		);
	}

	private static async Task AcceptAsync(TcpListener listener, ConcurrentQueue<string> connections, Cancel ct)
	{
		try
		{
			while (!ct.IsCancellationRequested)
			{
				using var client = await listener.AcceptTcpClientAsync(ct);
				using var stream = client.GetStream();
				var buffer = new byte[1024];
				var read = await stream.ReadAsync(buffer, ct);
				var firstLine = System.Text.Encoding.ASCII.GetString(buffer, 0, read).Split('\r', '\n')[0];
				connections.Enqueue(HostOfRequestLine(firstLine));
				await stream.WriteAsync("HTTP/1.1 502 Bad Gateway\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"u8.ToArray(), ct);
			}
		}
		catch (OperationCanceledException) { }
		catch (ObjectDisposedException) { }
		catch (SocketException) { }
	}

	private static string HostOfTags(Activity activity) =>
		activity.GetTagItem("server.address") as string
			?? (activity.GetTagItem("url.full") is string url && Uri.TryCreate(url, UriKind.Absolute, out var uri)
				? uri.Host
				: string.Empty);

	/// <summary>
	/// <c>CONNECT host:443 HTTP/1.1</c> or <c>GET http://host/path HTTP/1.1</c>: the host. A client that uses a proxy sends one of those; a
	/// plain <c>GET /</c> is something else knocking on the port, such as a scanner, and is not a request the code under test made.
	/// </summary>
	private static string HostOfRequestLine(string line)
	{
		if (line.Split(' ', StringSplitOptions.RemoveEmptyEntries) is not [var method, var target, ..])
			return string.Empty;
		if (method == "CONNECT")
			return Uri.TryCreate($"http://{target}", UriKind.Absolute, out var host) ? host.Host : target;
		return target.Contains("://", StringComparison.Ordinal) && Uri.TryCreate(target, UriKind.Absolute, out var uri)
			? uri.Host
			: string.Empty;
	}

	private static string[] ListOf(string folder) =>
		Directory.Exists(folder)
			? Directory
				.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
				.Select(f => Path.GetRelativePath(folder, f).Replace('\\', '/'))
				.Order(StringComparer.Ordinal)
				.ToArray()
			: [];
}
