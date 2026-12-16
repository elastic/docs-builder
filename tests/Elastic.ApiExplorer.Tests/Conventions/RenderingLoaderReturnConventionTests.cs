// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Reflection;
using System.Text.Json.Serialization;
using AwesomeAssertions;
using Elastic.ApiExplorer.Model;
using Elastic.Markdown.Myst.Directives.Settings;

namespace Elastic.ApiExplorer.Tests.Conventions;

/// <summary>
/// The documentation-rendering side of the loader convention (see <c>LoaderReturnConventionTests</c> in the changelog tests, which scans the
/// configuration assembly): a loader never hands back a nullable payload and never reports through a bool and an out record. It returns
/// <c>LoadResult&lt;T&gt;</c>, <c>ReadResult&lt;T&gt;</c> or another explicit union, so the compiler makes every caller handle each case.
/// </summary>
public class RenderingLoaderReturnConventionTests
{
	private static readonly Assembly[] LoaderAssemblies = [typeof(OpenApiReader).Assembly, typeof(SettingsBlock).Assembly];

	// Loaders that return a nullable payload. Nothing is accepted here: convert the loader instead.
	private static readonly HashSet<string> NullablePayloadDebt = new(StringComparer.Ordinal);

	// Keyed lookups that keep bool Try*(out), each with the reason. `false` means "absent", and the out value is never a record or an error message.
	private static readonly Dictionary<string, string> AcceptedKeyedLookups = new(StringComparer.Ordinal);

	[Test]
	public void Loaders_DoNotReportThroughBoolAndOut_BeyondTheAcceptedLookups()
	{
		var offenders = AllLoaderMethods()
			.Where(
				m => m.Name.StartsWith("Try", StringComparison.Ordinal) && m.ReturnType == typeof(bool) && m.GetParameters().Any(
					p => p.IsOut && !p.ParameterType.GetElementType()!.IsValueType
				)
			)
			.Select(Name)
			.Distinct(StringComparer.Ordinal)
			.Order(StringComparer.Ordinal)
			.ToList();

		offenders
			.Except(AcceptedKeyedLookups.Keys)
			.ToList()
			.Should()
			.BeEmpty("a loader returns LoadResult<T>, ReadResult<T> or another explicit union, never bool plus an out record");
		AcceptedKeyedLookups
			.Keys
			.Except(offenders)
			.Should()
			.BeEmpty("these lookups no longer use bool and out: remove them from the accepted list");
		AcceptedKeyedLookups.Values.Should().OnlyContain(reason => !string.IsNullOrWhiteSpace(reason), "every accepted lookup states why");
	}

	[Test]
	public void Loaders_DoNotReturnANullablePayload_BeyondTheKnownDebt()
	{
		var nullability = new NullabilityInfoContext();
		var offenders = AllLoaderMethods()
			.Where(m => ReturnsNullablePayload(m, nullability))
			.Select(Name)
			.Distinct(StringComparer.Ordinal)
			.Order(StringComparer.Ordinal)
			.ToList();

		offenders
			.Except(NullablePayloadDebt)
			.ToList()
			.Should()
			.BeEmpty("a loader returns LoadResult<T>, ReadResult<T> or another explicit union, never T? or Task<T?>");
		NullablePayloadDebt
			.Except(offenders)
			.Should()
			.BeEmpty("these loaders no longer return a nullable payload: remove them from the debt list");
	}

	private static string Name(MethodInfo method) => $"{method.DeclaringType!.Name}.{method.Name}";

	private static IEnumerable<MethodInfo> AllLoaderMethods() =>
		LoaderAssemblies
			.SelectMany(a => a.GetTypes())
			.SelectMany(
				t => t.GetMethods(
					BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly
				)
			)
			.Where(m => IsLoaderName(m.Name) && !m.IsSpecialName && !IsSerializationMachinery(m.DeclaringType!));

	// YAML and JSON converters must return null for a null node, and the generated serializer contexts and compiler-generated types are not loaders.
	private static bool IsSerializationMachinery(Type type) =>
		type.Name.EndsWith("Converter", StringComparison.Ordinal)
			|| type.Name.EndsWith("YamlStaticContext", StringComparison.Ordinal)
			|| typeof(JsonSerializerContext).IsAssignableFrom(type)
			|| type.Name.StartsWith('<');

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
