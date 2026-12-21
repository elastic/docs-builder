// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Reflection;
using AwesomeAssertions;
using Elastic.Documentation.Diagnostics;
using ClrAssembly = System.Reflection.Assembly;

namespace Elastic.Documentation.Build.Tests.Conventions;

/// <summary>
/// The fetch side of the loader convention (see <c>LoaderReturnConventionTests</c> in the changelog tests): a fetcher never hands back a nullable
/// payload, a bool plus an out value, or a tuple that carries a flag or a nullable. Each of them lets "the server failed" pass for "there is nothing
/// there", so every caller decides for itself. A fetcher returns <see cref="FetchResult{T}"/> (fetched, not found, failed) or another explicit union,
/// and the compiler makes every caller handle each case. The list below is the debt that predates the rule: it may only shrink.
/// </summary>
public class FetcherReturnConventionTests
{
	// "A fetcher" is a type named *Fetcher or *Client, or any type that holds an HttpClient, an HttpMessageHandler or an IHttpClientFactory (a field of
	// it or a parameter of a constructor), and the rule is about its public methods.
	private static readonly string[] OwnPrefixes =
	[
		"Elastic.Documentation",
		"Elastic.Markdown",
		"Elastic.ApiExplorer",
		"Elastic.Changelog",
		"Elastic.Codex",
		"Elastic.LegacyDocs",
		"docs-builder", // the CLI and docs-builder-api
		"essc"
	];

	private static readonly Type[] HttpTypes = [typeof(HttpClient), typeof(HttpMessageHandler), typeof(IHttpClientFactory)];

	// Declaring type and method of every fetcher method that still returns a nullable payload, a bool plus an out value or a tuple. Converting one
	// means deleting its entry. Sorted by type and method; each entry says where it is and why it is not converted yet.
	private static readonly Dictionary<string, string> Debt = new(StringComparer.Ordinal)
	{
		// src/services/Elastic.Changelog/Bundling/ChangelogConfigResolver.cs: ChangelogConfigResult(string? Content, bool Failed) already tells a 404 from a failed request, but as a flag and a nullable. Convert with the other changelog fetchers.
		["ChangelogConfigResolver.ResolveAsync"] = "returns a record of a nullable Content and a Failed flag",
		// src/services/Elastic.Changelog/GitHub/GitHubApiTransport.cs: the GitHub transport hands out the response, null after reporting a dropped connection. Its callers (the GraphQL batch runner and the PR evaluators) decide each.
		["GitHubApiTransport.PostGraphQlOrNullAsync"] = "returns a null response after reporting through a callback",
		// src/services/Elastic.Changelog/GitHub/GitHubApiTransport.cs: not a fetch: reads the token the transport sends. Null means no token is configured, which every caller answers the same way.
		["GitHubApiTransport.ResolveToken"] =
			"returns null when no token is configured (not a fetch; kept on the list because the type is)",
		// src/services/Elastic.Changelog/Bundling/PromotionReportParser.cs: fetches and parses a promotion report URL; null after emitting errors.
		["PromotionReportParser.ParseReportToPrUrlsAsync"] = "returns null after emitting errors",
		// src/services/Elastic.Changelog/Serverless/ServerlessBundler.cs: GitHub contents and tree reads for the serverless release; null on any failure including a 404.
		["ServerlessBundler.GetJsonAsync"] = "returns null for a missing or failed request alike",
		["ServerlessBundler.GetRawAsync"] = "returns null for a missing or failed request alike"
	};

	[Test]
	public void Fetchers_DoNotReturnAnAmbiguousOutcome_BeyondTheKnownDebt()
	{
		var offenders = Offenders().ToList();

		string
			.Join(", ", offenders.Except(Debt.Keys))
			.Should()
			.BeEmpty(
				"a fetcher returns FetchResult<T> or another explicit union, never T?, Task<T?>, bool plus an out value or a tuple with a flag or a nullable"
			);
		Debt
			.Keys
			.Except(offenders)
			.Should()
			.BeEmpty("these fetchers no longer return an ambiguous outcome: remove them from the debt list");
		Debt.Values.Should().OnlyContain(reason => !string.IsNullOrWhiteSpace(reason), "every entry says where it is and why it waits");
		Debt.Keys.Should().BeInAscendingOrder(StringComparer.Ordinal, "the debt list is sorted");
	}

	[Test]
	public void Fetchers_ScanCoversTheConvertedFetchers()
	{
		var scanned = FetcherTypes().Select(t => t.Name).ToList();

		scanned.Should().Contain([
			"CdnChangelogEntryFetcher",
			"CdnChangelogFetcher",
			"DocSetConfigurationCrossLinkFetcher",
			"ReleaseNotesFetcher",
			"VersionIndexClient",
			"ContentStackClient",
			"LlmGatewayAskAiGateway",
			"GitHubApiTransport"
		]);
	}

	private static IEnumerable<string> Offenders()
	{
		var nullability = new NullabilityInfoContext();
		return FetcherTypes()
			.SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
			.Where(m => !m.IsSpecialName && IsAmbiguous(m, nullability))
			.Select(m => $"{m.DeclaringType!.Name}.{m.Name}")
			.Distinct(StringComparer.Ordinal)
			.Order(StringComparer.Ordinal);
	}

	private static IEnumerable<Type> FetcherTypes() =>
		LoadProductAssemblies()
			.SelectMany(SafeTypes)
			.Where(
				t => t is { IsClass: true, IsGenericTypeDefinition: false } && !t.Name.StartsWith('<') &&
					!t.IsDefined(typeof(System.Runtime.CompilerServices.CompilerGeneratedAttribute))
			)
			.Where(t => IsNamedLikeAFetcher(t) || HoldsAnHttpClient(t));

	private static bool IsNamedLikeAFetcher(Type type) =>
		type.Name.EndsWith("Fetcher", StringComparison.Ordinal) || type.Name.EndsWith("Client", StringComparison.Ordinal);

	private static bool HoldsAnHttpClient(Type type)
	{
		const BindingFlags all = BindingFlags.Public
			| BindingFlags.NonPublic
			| BindingFlags.Instance
			| BindingFlags.Static
			| BindingFlags.DeclaredOnly;
		return type.GetFields(all).Any(f => HttpTypes.Contains(f.FieldType))
			|| type.GetConstructors(all).Any(c => c.GetParameters().Any(p => HttpTypes.Contains(p.ParameterType)));
	}

	private static bool IsAmbiguous(MethodInfo method, NullabilityInfoContext nullability)
	{
		if (method.ReturnType == typeof(bool) && method.GetParameters().Any(p => p.IsOut))
			return true;

		var info = nullability.Create(method.ReturnParameter);
		if (info.Type.IsGenericType && IsTaskLike(info.Type) && info.GenericTypeArguments is [var payload])
			info = payload;
		return IsNullable(info) || IsFlagOrNullableTuple(info) || IsFlagAndNullableRecord(info.Type);
	}

	private static bool IsNullable(NullabilityInfo info) =>
		info.Type != typeof(void)
			&& (Nullable.GetUnderlyingType(info.Type) is not null
				|| (!info.Type.IsValueType && info.ReadState == NullabilityState.Nullable));

	// (T? Value, string? Error), (bool Found, T Value): a tuple whose element says "there is nothing" or "it worked" beside the payload.
	private static bool IsFlagOrNullableTuple(NullabilityInfo info) =>
		info.Type.IsGenericType
			&& info.Type.FullName?.StartsWith("System.ValueTuple`", StringComparison.Ordinal) == true
			&& info.GenericTypeArguments.Any(e => e.Type == typeof(bool) || IsNullable(e));

	// ChangelogConfigResult(string? Content, bool Failed): a record that pairs a payload that may be null with a flag is the same tuple under a name.
	private static bool IsFlagAndNullableRecord(Type type)
	{
		if (
			!type.IsClass
			|| type == typeof(string)
			|| type.IsAbstract
			|| type.FullName?.StartsWith("System.", StringComparison.Ordinal) == true
		)
			return false;

		var nullability = new NullabilityInfoContext();
		var properties = type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
		return properties.Any(p => p.PropertyType == typeof(bool) && FlagNames.Contains(p.Name))
			&& properties.Any(p => IsNullable(nullability.Create(p)));
	}

	private static readonly string[] FlagNames = ["Success", "Succeeded", "Failed", "Found", "NotFound", "Ok", "HasError"];

	private static bool IsTaskLike(Type type)
	{
		var definition = type.GetGenericTypeDefinition();
		return definition == typeof(Task<>) || definition == typeof(ValueTask<>);
	}

	private static List<ClrAssembly> LoadProductAssemblies()
	{
		var assemblies = new List<ClrAssembly>();
		foreach (var path in Directory.EnumerateFiles(AppContext.BaseDirectory, "*.dll"))
		{
			var name = AssemblyName.GetAssemblyName(path);
			if (
				name.Name!.EndsWith(".Tests", StringComparison.Ordinal)
				|| !OwnPrefixes.Any(prefix => name.Name.StartsWith(prefix, StringComparison.Ordinal))
			)
				continue;
			assemblies.Add(ClrAssembly.Load(name));
		}
		return assemblies;
	}

	private static Type[] SafeTypes(ClrAssembly assembly)
	{
		try
		{
			return assembly.GetTypes();
		}
		catch (ReflectionTypeLoadException ex)
		{
			return ex.Types.OfType<Type>().ToArray();
		}
	}
}
