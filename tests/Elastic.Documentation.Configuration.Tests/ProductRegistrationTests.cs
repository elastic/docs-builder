// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Collections;
using AwesomeAssertions;
using Elastic.Documentation.Catalog;
using Elastic.Documentation.Configuration.Products;
using Elastic.Documentation.Configuration.Versions;
using Elastic.Documentation.FileSystems;
using Microsoft.Extensions.Logging.Abstractions;
using SharpYaml;

namespace Elastic.Documentation.Configuration.Tests;

/// <summary>
/// Registering a product touches several files: <c>config/products.yml</c>, <c>config/versions.yml</c>, the
/// <see cref="VersioningSystemId"/> enum and the updatecli bump in <c>.github/updatecli/updatecli.d/versions.yml</c>.
/// These tests read the real files, so a pull request that registers a product fails here with the name of the
/// file that is missing, before the build or a deploy preview does.
/// </summary>
public class ProductRegistrationTests
{
	private const string UpdatecliFile = ".github/updatecli/updatecli.d/versions.yml";

	/// <summary>
	/// Versioning systems that release notes products use, and that updatecli does not bump yet. Their
	/// <c>current</c> value in <c>versions.yml</c> is edited by hand. This list only shrinks: add a source
	/// and a target to <c>updatecli.d/versions.yml</c> and remove the entry. Do not add a new system here.
	/// </summary>
	private static readonly HashSet<string> ManuallyBumped = new(StringComparer.Ordinal)
	{
		// stack is documented as manual in config/versions.yml
		"stack",
		"apm-attacher",
		"apm-lambda",
		"cloud-terraform",
		"ece",
		"ecs",
		"esf",
		"ecs-logging-dotnet",
		"ecs-logging-go-logrus",
		"ecs-logging-go-zap",
		"ecs-logging-go-zerolog",
		"ecs-logging-java",
		"ecs-logging-nodejs",
		"ecs-logging-php",
		"ecs-logging-python",
		"ecs-logging-ruby"
	};

	/// <summary>
	/// Systems whose updatecli source reads a different repository than the <c>repository:</c> of their product in
	/// <c>products.yml</c>. Either the product's <c>repository:</c> or the source is wrong, and nobody checked.
	/// This list only shrinks. A new system must match.
	/// </summary>
	private static readonly HashSet<string> SourceRepositoryDiffers = new(StringComparer.Ordinal)
	{
		"apm-agent-node",
		"ecctl",
		"eck",
		"edot-cf-aws",
		"edot-cf-azure",
		"edot-cf-gcp",
		"terraform-google-edot-cf"
	};

	/// <summary>Enum members that have no entry in <c>versions.yml</c>. This list only shrinks. A new member needs an entry.</summary>
	private static readonly HashSet<string> EnumWithoutVersionsEntry = new(StringComparer.Ordinal) { "apm-agent-android", "apm-agent-ios" };

	[Test]
	public void EveryVersioningSystemInVersionsYml_IsAnEnumMember_AndTheOtherWayAround()
	{
		var systems = LoadVersioningSystems();
		var inYaml = systems.VersioningSystems.Keys.ToHashSet();

		var missingFromYaml = Enum
			.GetValues<VersioningSystemId>()
			.Where(id => id != VersioningSystemId.None && !inYaml.Contains(id))
			.Select(id => id.ToStringFast(true))
			.Where(id => !EnumWithoutVersionsEntry.Contains(id))
			.Order()
			.ToList();

		missingFromYaml.Should().BeEmpty(
			"every VersioningSystemId needs an entry in config/versions.yml (add base and current), but these have none"
		);
	}

	[Test]
	public void EveryVersioningSystem_HasABaseThatIsNotAfterCurrent()
	{
		var systems = LoadVersioningSystems();

		var invalid = systems
			.VersioningSystems
			.Values
			.Where(v => v.Base > v.Current)
			.Select(v => $"{v.Id.ToStringFast(true)}: base {v.Base} is after current {v.Current}")
			.Order()
			.ToList();

		invalid.Should().BeEmpty("config/versions.yml needs base <= current for every system");
	}

	[Test]
	public void ReleaseNotesProducts_HaveAnUpdatecliBump_ForTheirVersioningSystem()
	{
		var products = LoadProducts();
		var updatecli = LoadUpdatecli();

		var violations = new List<string>();
		var checkedSystems = new HashSet<string>();

		foreach (var product in products.Products.Values.OrderBy(p => p.Id, StringComparer.Ordinal))
		{
			if (!product.Features.ParticipatesInReleaseNotes)
				continue;
			if (ReferenceEquals(product.VersioningSystem, VersioningSystem.None) || product.VersioningSystem.IsVersionless)
				continue;

			var system = product.VersioningSystem.Id.ToStringFast(true);
			if (ManuallyBumped.Contains(system))
				continue;
			// Several products can share one system; the system needs one wired bump, and it must come from one of their repositories.
			if (!checkedSystems.Add(system))
				continue;

			var sharing = products
				.Products
				.Values
				.Where(p => p.Features.ParticipatesInReleaseNotes && p.VersioningSystem.Id == product.VersioningSystem.Id)
				.Select(p => p.Repository)
				.ToHashSet(StringComparer.Ordinal);

			var key = $"versioning_systems.{system}.current";
			var target = updatecli.Targets.FirstOrDefault(t => t.Key == key && t.File == "config/versions.yml");
			if (target is null)
			{
				violations.Add(
					$"{system} (product '{product.Id}'): {UpdatecliFile} has no target with key '{key}'. Add a githubrelease source and a yaml target, so `current` is bumped by the updatecli workflow."
				);
				continue;
			}

			if (!updatecli.Sources.TryGetValue(target.SourceId ?? "", out var source))
			{
				violations.Add(
					$"{system}: the updatecli target for '{key}' names sourceid '{target.SourceId}', which is not a source in {UpdatecliFile}."
				);
				continue;
			}

			if (source.Kind != "githubrelease")
				violations.Add($"{system}: the updatecli source '{target.SourceId}' has kind '{source.Kind}', expected 'githubrelease'.");
			else if (source.Owner != "elastic" || (!SourceRepositoryDiffers.Contains(system) && !sharing.Contains(source.Repository ?? "")))
				violations.Add(
					$"{system}: the updatecli source '{target.SourceId}' reads {source.Owner}/{source.Repository}, but the product repositories are elastic/{string.Join(", elastic/", sharing.Order())}."
				);
		}

		string
			.Join("\n", violations)
			.Should()
			.BeEmpty("a release notes product needs its versioning system bumped from its GitHub releases");
	}

	[Test]
	public void Allowlists_HoldNoStaleEntries()
	{
		var updatecli = LoadUpdatecli();
		var systems = LoadVersioningSystems().VersioningSystems.Keys.Select(id => id.ToStringFast(true)).ToHashSet();

		var stale = new List<string>();
		stale.AddRange(
			ManuallyBumped.Where(system => updatecli.Targets.Any(t => t.Key == $"versioning_systems.{system}.current")).Select(
				system => $"{system} is bumped by updatecli now: remove it from ManuallyBumped"
			)
		);
		stale.AddRange(
			SourceRepositoryDiffers.Where(system => !updatecli.Targets.Any(t => t.Key == $"versioning_systems.{system}.current")).Select(
				system => $"{system} has no updatecli target: remove it from SourceRepositoryDiffers"
			)
		);
		stale.AddRange(
			EnumWithoutVersionsEntry.Where(system => systems.Contains(system)).Select(
				system => $"{system} has a versions.yml entry now: remove it from EnumWithoutVersionsEntry"
			)
		);
		stale.AddRange(
			ManuallyBumped
				.Concat(SourceRepositoryDiffers)
				.Where(system => !systems.Contains(system))
				.Select(system => $"{system} is not in versions.yml: remove it from the allowlists")
		);

		string.Join("\n", stale.Order()).Should().BeEmpty("the allowlists only shrink");
	}

	private static VersioningSystemCatalog LoadVersioningSystems() =>
		new ConfigurationFileProvider(new NullLoggerFactory(), new ConfigurationFileSystem()).CreateVersionConfiguration();

	private static ProductCatalog LoadProducts()
	{
		var provider = new ConfigurationFileProvider(new NullLoggerFactory(), new ConfigurationFileSystem());
		return provider.CreateProducts(provider.CreateVersionConfiguration());
	}

	private sealed record UpdatecliSource(string? Kind, string? Owner, string? Repository);

	private sealed record UpdatecliTarget(string? Key, string? File, string? SourceId);

	private sealed record UpdatecliConfig(Dictionary<string, UpdatecliSource> Sources, List<UpdatecliTarget> Targets);

	private static UpdatecliConfig LoadUpdatecli()
	{
		var path = Path.Join(Paths.WorkingDirectoryRoot.FullName, UpdatecliFile.Replace('/', Path.DirectorySeparatorChar));
		File.Exists(path).Should().BeTrue($"expected {UpdatecliFile} at {path}");
		var root = YamlSerializer.Deserialize<Dictionary<string, object>>(File.ReadAllText(path)) ?? [];

		var sources = new Dictionary<string, UpdatecliSource>();
		foreach (var (name, value) in Entries(root.GetValueOrDefault("sources")))
		{
			var spec = Child(value, "spec");
			sources[name] = new UpdatecliSource(Text(value, "kind"), Text(spec, "owner"), Text(spec, "repository"));
		}

		var targets = new List<UpdatecliTarget>();
		foreach (var (_, value) in Entries(root.GetValueOrDefault("targets")))
		{
			var spec = Child(value, "spec");
			targets.Add(new UpdatecliTarget(Text(spec, "key"), Text(spec, "file"), Text(value, "sourceid")));
		}

		return new UpdatecliConfig(sources, targets);
	}

	private static IEnumerable<(string Name, object? Value)> Entries(object? node) =>
		node is IDictionary dictionary ? dictionary.Keys.Cast<object>().Select(k => (k.ToString() ?? "", (object?)dictionary[k])) : [];

	private static object? Child(object? node, string key) =>
		node is IDictionary dictionary && dictionary.Contains(key) ? dictionary[key] : null;

	private static string? Text(object? node, string key) => Child(node, key)?.ToString();
}
