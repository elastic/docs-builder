// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Documentation.Catalog;
using Elastic.Documentation.Versions;
using SharpYaml.Serialization;

namespace Elastic.Documentation.Configuration.Versions;

internal static class VersionsConfigurationExtensions
{
	public static VersioningSystemCatalog CreateVersionConfiguration(this ConfigurationFileProvider provider)
	{
		var versionFilePath = provider.VersionFile;

		return ToCatalog(ConfigurationFileProvider.Deserialize<VersionsConfigDto>(versionFilePath.OpenText(), versionFilePath.FullName));
	}

	internal static VersioningSystemCatalog ToCatalog(VersionsConfigDto versionsDto)
	{
		var versions = versionsDto.VersioningSystems.ToDictionary(
			kvp => ToVersioningSystemId(kvp.Key),
			kvp => new VersioningSystem
			{
				Id = ToVersioningSystemId(kvp.Key),
				Base = ToSemVersion(kvp.Value.Base),
				Current = ToSemVersion(kvp.Value.Current)
			}
		);
		var config = new VersioningSystemCatalog { VersioningSystems = versions };

		return config;
	}

	internal static VersioningSystemId ToVersioningSystemId(string id)
	{
		if (!VersioningSystemId.TryParse(id, out var versioningSystemId))
			throw new InvalidOperationException(
				$"Could not parse versioning system id '{id}': the key of a versioning system in versions.yml must not be empty."
			);
		return versioningSystemId;
	}

	private static SemVersion ToSemVersion(string semVer)
	{
		var fullVersion = semVer.Split('.').Length switch
		{
			0 => semVer + "0.0.0",
			1 => semVer + ".0.0",
			2 => semVer + ".0",
			_ => semVer
		};
		if (!SemVersion.TryParse(fullVersion, out var version))
			throw new InvalidOperationException($"Could not parse version {semVer}");
		return version;
	}
}

// Private DTOs for deserialization. These match the YAML structure directly.

public sealed record VersionsConfigDto
{
	public Dictionary<string, VersioningSystemDto> VersioningSystems { get; set; } = [];
}

public sealed record VersioningSystemDto
{
	[YamlPropertyName("base")]
	public string Base { get; set; } = string.Empty;
	[YamlPropertyName("current")]
	public string Current { get; set; } = string.Empty;
}
