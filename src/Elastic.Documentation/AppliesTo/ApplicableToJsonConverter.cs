// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Text.Json;
using System.Text.Json.Serialization;
using Elastic.Documentation.Versions;

namespace Elastic.Documentation.AppliesTo;

/// <summary>
/// JSON converter for ApplicableTo that serializes to a flat array of objects with:
/// - type: stack, deployment, serverless, cloud, or product
/// - sub-type: the property name (e.g., "self", "ece", "elasticsearch", "vectordb", "ecctl")
/// - lifecycle: the lifecycle value (if applicable)
/// - version: the version value (if applicable)
/// </summary>
public class ApplicableToJsonConverter : JsonConverter<ApplicableTo>
{
	public override ApplicableTo? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
	{
		if (reader.TokenType == JsonTokenType.Null)
			return null;

		if (reader.TokenType != JsonTokenType.StartArray)
			throw new JsonException("Expected array");

		// Items per (wire type, sub-type), in the order read. Stack and cloud take their items whatever the sub-type says.
		var read = new Dictionary<(string Type, string SubType), List<Applicability>>();
		var groupsRead = new HashSet<string>();

		while (reader.Read())
		{
			if (reader.TokenType == JsonTokenType.EndArray)
				break;

			if (reader.TokenType != JsonTokenType.StartObject)
				throw new JsonException("Expected object");

			string? type = null;
			string? subType = null;
			var lifecycle = ProductLifecycle.GenerallyAvailable;
			VersionSpec? version = null;

			while (reader.Read())
			{
				if (reader.TokenType == JsonTokenType.EndObject)
					break;

				if (reader.TokenType != JsonTokenType.PropertyName)
					throw new JsonException("Expected property name");

				var propertyName = reader.GetString();
				_ = reader.Read();

				switch (propertyName)
				{
					case "type":
						type = reader.GetString();
						break;
					case "sub_type":
						subType = reader.GetString();
						break;
					case "lifecycle":
						var lifecycleStr = reader.GetString();
						if (lifecycleStr != null)
							lifecycle = ParseLifecycle(lifecycleStr);
						break;
					case "version":
						var versionStr = reader.GetString();
						if (versionStr != null)
						{
							// Handle "all" explicitly for AllVersionsSpec
							if (string.Equals(versionStr.Trim(), "all", StringComparison.OrdinalIgnoreCase))
								version = AllVersionsSpec.Instance;
							else if (VersionSpec.TryParse(versionStr, out var v))
								version = v;
						}
						break;
				}
			}

			if (string.IsNullOrEmpty(type) || string.IsNullOrEmpty(subType))
				throw new JsonException("Missing type or sub-type");

			var applicability = new Applicability { Lifecycle = lifecycle, Version = version };

			var group = type switch
			{
				"stack" or "cloud" => type,
				"product" when subType == "product" => type,
				"deployment" or "serverless" => type,
				"product" => ApplicabilityKeys.Products,
				_ => null
			};
			if (group is null)
				continue;
			// A group written with no key the model knows still reads back as an (empty) group.
			_ = groupsRead.Add(group);
			var subTypeKey = type is "stack" or "cloud" ? type : subType;
			if (!read.TryGetValue((type, subTypeKey), out var items))
				read[(type, subTypeKey)] = items = [];
			items.Add(applicability);
		}

		var result = new ApplicableTo();
		foreach (var key in ApplicabilityKeys.All)
		{
			var wireType = ApplicabilityKeys.WireType(key.Group);
			if (!TryGetItems(read, wireType, key, out var items))
				continue;
			result = key.Set(result, new AppliesCollection(items.ToArray()));
		}

		return EmptyGroupsRead(result, groupsRead);
	}

	private static bool TryGetItems(
		Dictionary<(string Type, string SubType), List<Applicability>> read,
		string wireType,
		ApplicabilityKey key,
		[System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out List<Applicability>? items
	)
	{
		if (key.ReadAlias is not null && read.TryGetValue((wireType, key.ReadAlias), out items))
			return true;
		return read.TryGetValue((wireType, key.WireName), out items);
	}

	private static ApplicableTo EmptyGroupsRead(ApplicableTo result, HashSet<string> groupsRead)
	{
		foreach (var group in ApplicabilityKeys.Groups)
		{
			if (groupsRead.Contains(group.Id) && group.Get(result) is null)
				result = group.Id switch
				{
					ApplicabilityKeys.Deployment => result with { Deployment = new DeploymentApplicability() },
					ApplicabilityKeys.Serverless => result with { Serverless = new ServerlessProjectApplicability() },
					_ => result with { ProductApplicability = new ProductApplicability() }
				};
		}
		return result;
	}

	public override void Write(Utf8JsonWriter writer, ApplicableTo value, JsonSerializerOptions options)
	{
		writer.WriteStartArray();

		foreach (var entry in value.Entries)
			WriteApplicabilityEntries(writer, entry.WireType, entry.WireName, entry.Items);

		writer.WriteEndArray();
	}

	private static ProductLifecycle ParseLifecycle(string lifecycleStr) => lifecycleStr.ToLowerInvariant() switch
	{
		"preview" => ProductLifecycle.TechnicalPreview,
		"experimental" => ProductLifecycle.Experimental,
		"beta" => ProductLifecycle.Beta,
		"ga" => ProductLifecycle.GenerallyAvailable,
		"deprecated" => ProductLifecycle.Deprecated,
		"removed" => ProductLifecycle.Removed,
		"unavailable" => ProductLifecycle.Unavailable,
		"development" => ProductLifecycle.Development,
		"planned" => ProductLifecycle.Planned,
		"discontinued" => ProductLifecycle.Discontinued,
		_ => ProductLifecycle.GenerallyAvailable
	};

	private static void WriteApplicabilityEntries(Utf8JsonWriter writer, string type, string subType, AppliesCollection collection)
	{
		foreach (var applicability in collection)
		{
			writer.WriteStartObject();
			writer.WriteString("type", type);
			writer.WriteString("sub_type", subType);

			// Write lifecycle
			var lifecycleName = applicability.Lifecycle switch
			{
				ProductLifecycle.TechnicalPreview => "preview",
				ProductLifecycle.Experimental => "experimental",
				ProductLifecycle.Beta => "beta",
				ProductLifecycle.GenerallyAvailable => "ga",
				ProductLifecycle.Deprecated => "deprecated",
				ProductLifecycle.Removed => "removed",
				ProductLifecycle.Unavailable => "unavailable",
				ProductLifecycle.Development => "development",
				ProductLifecycle.Planned => "planned",
				ProductLifecycle.Discontinued => "discontinued",
				_ => "ga"
			};
			writer.WriteString("lifecycle", lifecycleName);

			// Write the version
			if (applicability.Version is not null)
				writer.WriteString("version", applicability.Version.ToString());

			writer.WriteEndObject();
		}
	}
}
