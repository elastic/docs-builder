// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions;
using System.Reflection;
using AwesomeAssertions;
using Elastic.Changelog.Uploading;
using Elastic.Documentation.Configuration.Changelog;

namespace Elastic.Changelog.Tests.Conventions;

/// <summary>
/// A loader never hands back a nullable payload: null cannot say "invalid, errors already reported" apart from "absent", so each caller decides
/// for itself, and one of them once fell back to defaults and went on to delete files. A loader returns <c>LoadResult&lt;T&gt;</c> or another
/// explicit union, so the compiler makes every caller handle the invalid case. The list below is the debt that predates the rule: it may only shrink.
/// </summary>
public class LoaderReturnConventionTests
{
	private static readonly Assembly[] LoaderAssemblies =
	[
		typeof(ChangelogConfigurationLoader).Assembly,
		typeof(ChangelogUploadService).Assembly
	];

	// Declaring type and method of every loader that still returns a nullable payload; converting one means deleting its entry.
	private static readonly HashSet<string> Debt = new(StringComparer.Ordinal)
	{
		"RedirectFile.ReadLinkRedirect",
		"RedirectFile.ReadManyRedirects",
		"RedirectFile.ReadRedirects"
	};

	// A bool plus an out value is a loader only when false hides why. These answer one question about a key (is there an origin url in this
	// checkout, is there a problems file in this folder), "no" is all there is to say, and the out value is never meaningful on false.
	// A new entry needs the same argument; anything that reports an error or an exception through false is a LoadResult or a union instead.
	private static readonly HashSet<string> AcceptedKeyedLookups = new(StringComparer.Ordinal)
	{
		"GitRemoteConfigurationReader.TryReadOriginUrl",
		"GitRemoteConfigurationReader.TryReadOriginUrlFromConfigPath",
		"PreviewProblemsFile.TryRead"
	};

	[Test]
	public void Loaders_DoNotReportThroughBoolAndOut_BeyondTheKnownDebt()
	{
		// Loader-shaped: named like a loader, or a Try method that touches a file system or a stream, whatever it is called.
		var offenders = AllMethods()
			.Where(m => IsLoaderName(m.Name) || TouchesFiles(m))
			.Where(
				m => m.Name.StartsWith("Try", StringComparison.Ordinal) && m.ReturnType == typeof(bool) && m.GetParameters().Any(
					p => p.IsOut && !p.ParameterType.GetElementType()!.IsValueType
				)
			)
			.Select(m => $"{m.DeclaringType!.Name}.{m.Name}")
			.Distinct(StringComparer.Ordinal)
			.Order(StringComparer.Ordinal)
			.ToList();

		offenders
			.Except(AcceptedKeyedLookups)
			.ToList()
			.Should()
			.BeEmpty(
				"a loader returns LoadResult<T> or another explicit union, never bool plus an out record; a genuine keyed lookup is listed in AcceptedKeyedLookups"
			);
		AcceptedKeyedLookups
			.Except(offenders)
			.Should()
			.BeEmpty("these are no longer bool-and-out methods: remove them from the accepted keyed lookups");
	}

	[Test]
	public void Loaders_DoNotReturnANullablePayload_BeyondTheKnownDebt()
	{
		var offenders = Offenders().ToList();

		offenders.Except(Debt).ToList().Should().BeEmpty("a loader returns LoadResult<T> or another explicit union, never T? or Task<T?>");
		Debt.Except(offenders).Should().BeEmpty("these loaders no longer return a nullable payload: remove them from the debt list");
	}

	private static IEnumerable<string> Offenders()
	{
		var nullability = new NullabilityInfoContext();
		return AllLoaderMethods()
			.Where(m => ReturnsNullablePayload(m, nullability))
			.Select(m => $"{m.DeclaringType!.Name}.{m.Name}")
			.Distinct(StringComparer.Ordinal)
			.Order(StringComparer.Ordinal);
	}

	private static IEnumerable<MethodInfo> AllLoaderMethods() => AllMethods().Where(m => IsLoaderName(m.Name));

	private static IEnumerable<MethodInfo> AllMethods() =>
		LoaderAssemblies
			.SelectMany(a => a.GetTypes())
			.SelectMany(
				t => t.GetMethods(
					BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly
				)
			)
			.Where(m => !m.IsSpecialName && !IsSerializationMachinery(m.DeclaringType!));

	// YAML converters must return null for a null node, and the generated YamlStaticContext and JsonSerializerContext types read and look up converters: none is a loader.
	private static bool IsSerializationMachinery(Type type) =>
		type.Name.EndsWith("Converter", StringComparison.Ordinal)
			|| type.Name.EndsWith("JsonContext", StringComparison.Ordinal)
			|| type.Name == "YamlStaticContext"
			|| type.Name.StartsWith('<');

	private static bool TouchesFiles(MethodInfo method) => method.GetParameters().Any(p => FileTypes.Contains(p.ParameterType));

	private static readonly Type[] FileTypes = [typeof(IFileSystem), typeof(IFileInfo), typeof(IDirectoryInfo), typeof(Stream)];

	private static bool IsLoaderName(string name) => LoaderPrefixes.Any(prefix => name.StartsWith(prefix, StringComparison.Ordinal));

	private static readonly string[] LoaderPrefixes = ["Load", "Read", "TryLoad", "TryRead", "TryDeserialize"];

	private static bool ReturnsNullablePayload(MethodInfo method, NullabilityInfoContext nullability)
	{
		var info = nullability.Create(method.ReturnParameter);
		var (type, state, element) = (info.Type, info.ReadState, info);
		if (type.IsGenericType && IsTaskLike(type) && info.GenericTypeArguments is [var payload])
			(type, state, element) = (payload.Type, payload.ReadState, payload);

		// text and value types are not records; a record that is null is what this rule is about
		return type != typeof(string)
			&& !type.IsValueType
			&& type != typeof(void)
			&& element.ReadState == NullabilityState.Nullable
			&& state == NullabilityState.Nullable;
	}

	private static bool IsTaskLike(Type type)
	{
		var definition = type.GetGenericTypeDefinition();
		return definition == typeof(Task<>) || definition == typeof(ValueTask<>);
	}
}
