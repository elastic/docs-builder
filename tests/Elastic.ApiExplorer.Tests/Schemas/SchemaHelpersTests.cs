// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.ApiExplorer.Model;
using Microsoft.OpenApi;

namespace Elastic.ApiExplorer.Tests.Schemas;

public class SchemaHelpersTests
{
	[Test]
	[Arguments("_types.query_dsl.QueryContainer", "QueryContainer")]
	[Arguments("QueryContainer", "QueryContainer")]
	[Arguments("a.b.", "")]
	[Arguments("", "")]
	public void FormatSchemaName_SchemaId_KeepsTheLastSegment(string id, string expected) =>
		SchemaHelpers.FormatSchemaName(id).Should().Be(expected);

	[Test]
	public void TryGet_SchemaWithoutUnion_ReturnsTheSameEmptyMembersEveryTime()
	{
		var schema = new Microsoft.OpenApi.OpenApiSchema();

		_ = UnionSchemas.TryGet(schema, out _, out var first);
		_ = UnionSchemas.TryGet(schema, out _, out var second);

		first.Should().BeEmpty();
		second.Should().BeSameAs(first);
	}

	[Test]
	[Arguments("string")]
	[Arguments("number")]
	[Arguments("boolean")]
	[Arguments("object")]
	[Arguments("strings")]
	public void PrimitiveCssClassOrNull_Group1Atoms_ReturnsTypePrimitive(string name) =>
		SchemaHelpers.PrimitiveCssClassOrNull(name).Should().Be("type-primitive");

	[Test]
	[Arguments("Field")]
	[Arguments("TaskSettings")]
	[Arguments("string[]")]
	[Arguments(null)]
	public void PrimitiveCssClassOrNull_NonAtoms_ReturnsNull(string? name) => SchemaHelpers.PrimitiveCssClassOrNull(name).Should().BeNull();

	[Test]
	[Arguments("Field")]
	[Arguments("Id")]
	[Arguments("uint")]
	public void ValueCssClassOrNull_Group2Aliases_ReturnsTypeValue(string name) =>
		SchemaHelpers.ValueCssClassOrNull(name).Should().Be("type-value");

	[Test]
	[Arguments("string")]
	[Arguments("TaskSettings")]
	[Arguments(null)]
	public void ValueCssClassOrNull_NonAliases_ReturnsNull(string? name) => SchemaHelpers.ValueCssClassOrNull(name).Should().BeNull();

	[Test]
	public void TypeAtomCssClassOrNull_PrefersPrimitiveOverValue() =>
		SchemaHelpers.TypeAtomCssClassOrNull("string").Should().Be("type-primitive");

	[Test]
	public void TypeAtomCssClassOrNull_Alias_ReturnsTypeValue() => SchemaHelpers.TypeAtomCssClassOrNull("Field").Should().Be("type-value");

	[Test]
	public void TypeAtomCssClassOrNull_NamedObject_ReturnsTypeObject() =>
		SchemaHelpers.TypeAtomCssClassOrNull("TaskSettings").Should().Be("type-object");

	[Test]
	public void TypeAtomCssClassOrNull_NameOfATypeWithItsOwnPage_IsAnObjectUntilLinked() =>
		SchemaHelpers.TypeAtomCssClassOrNull("QueryContainer").Should().Be("type-object", "only a real link, by $ref id, gets type-linked");

	[Test]
	[Arguments("union", "type-wrapper union-icon")]
	[Arguments("enum", "type-wrapper enum-icon")]
	[Arguments("oneOf", "type-wrapper")]
	public void TypeAtomCssClassOrNull_ShapeName_ReturnsTypeWrapper(string name, string expected) =>
		SchemaHelpers.TypeAtomCssClassOrNull(name).Should().Be(expected);

	[Test]
	public void TypeAtomCssClassOrNull_Array_StaysPrimitiveNotShape() =>
		SchemaHelpers.TypeAtomCssClassOrNull("array").Should().Be("type-primitive");

	[Test]
	public void TypeAtomCssClassOrNull_Unknown_ReturnsNull() => SchemaHelpers.TypeAtomCssClassOrNull("unknown").Should().BeNull();

	[Test]
	[Arguments("string | string[]")]
	[Arguments("string[]")]
	[Arguments("string to HighlightField")]
	public void TypeAtomCssClassOrNull_CompoundFormula_ReturnsNull(string name) =>
		SchemaHelpers.TypeAtomCssClassOrNull(name).Should().BeNull();

	[Test]
	public void UnionOptionClasses_NamedObject_IncludesTypeObject() =>
		SchemaHelpers.UnionOptionClasses(true, "TaskSettings").Should().Be("union-type-option type-object");

	[Test]
	public void UnionOptionClasses_NameOfATypeWithItsOwnPage_IsAnObjectUntilLinked() =>
		SchemaHelpers.UnionOptionClasses(true, "AggregationContainer").Should().Be("union-type-option type-object");

	[Test]
	public void UnionOptionClasses_PrimitiveTypeOption_IncludesTypePrimitive() =>
		SchemaHelpers.UnionOptionClasses(true, "string").Should().Be("union-type-option type-primitive");

	[Test]
	public void UnionOptionClasses_ValueTypeOption_IncludesTypeValue() =>
		SchemaHelpers.UnionOptionClasses(true, "Field").Should().Be("union-type-option type-value");

	[Test]
	public void UnionOptionClasses_Literal_DoesNotIncludeTypePrimitive() =>
		SchemaHelpers.UnionOptionClasses(false, "false_positive").Should().Be("union-option");

	[Test]
	[Arguments("Security_Lists_API_ListMetadata")]
	[Arguments("Security_Lists_API_ListType")]
	[Arguments("Cases_case_description")]
	public void IsInternalSchemaName_CodegenIds_ReturnsTrue(string name) => SchemaHelpers.IsInternalSchemaName(name).Should().BeTrue();

	[Test]
	[Arguments("Field")]
	[Arguments("SearchMode")]
	[Arguments("QueryContainer")]
	[Arguments("string")]
	[Arguments("Field | Field[]")]
	[Arguments(null)]
	public void IsInternalSchemaName_ReadableNames_ReturnsFalse(string? name) =>
		SchemaHelpers.IsInternalSchemaName(name).Should().BeFalse();

	[Test]
	[Arguments("Security_Lists_API_PlatformErrorResponse", "PlatformErrorResponse")]
	[Arguments("Security_Lists_API_SiemErrorResponse", "SiemErrorResponse")]
	[Arguments("Field", "Field")]
	[Arguments("QueryContainer", "QueryContainer")]
	[Arguments("bedrock_config", "bedrock_config")]
	[Arguments("params_property_apm_anomaly", "params_property_apm_anomaly")]
	[Arguments("Security_Lists_API_list_item", "Security_Lists_API_list_item")]
	public void ReadableSchemaName_CodegenIds_UsesLastSegment(string input, string expected) =>
		SchemaHelpers.ReadableSchemaName(input).Should().Be(expected);

	[Test]
	[Arguments("bedrock_config", true)]
	[Arguments("no_data", true)]
	[Arguments("Security_Lists_API_ListMetadata", false)]
	[Arguments("QueryContainer", false)]
	[Arguments("string", false)]
	[Arguments(null, false)]
	public void IsSnakeCaseName_Ids_MatchesOnlyLowercaseSnakeCase(string? name, bool expected) =>
		SchemaHelpers.IsSnakeCaseName(name).Should().Be(expected);

	[Test]
	public void GetPrimitiveTypeName_SeveralTypes_ListsEveryTypeButNull()
	{
		SchemaHelpers.GetPrimitiveTypeName(JsonSchemaType.Number | JsonSchemaType.String).Should().Be("number | string");
		SchemaHelpers
			.GetPrimitiveTypeName(JsonSchemaType.Boolean | JsonSchemaType.Number | JsonSchemaType.String)
			.Should()
			.Be("boolean | number | string");
		SchemaHelpers.GetPrimitiveTypeName(JsonSchemaType.String | JsonSchemaType.Object).Should().Be("string | object");
		SchemaHelpers.GetPrimitiveTypeName(JsonSchemaType.String | JsonSchemaType.Null).Should().Be("string");
		SchemaHelpers.GetPrimitiveTypeName(JsonSchemaType.Null).Should().Be("null");
		SchemaHelpers.GetPrimitiveTypeName(JsonSchemaType.Integer).Should().Be("integer");
	}

	[Test]
	[Arguments("string | object", true)]
	[Arguments("boolean | number | string", true)]
	[Arguments("string", true)]
	[Arguments("Cat | Dog", false)]
	[Arguments("QueryContainer", false)]
	public void IsPrimitiveTypeName_SingleAndMultiTypeNames(string name, bool expected) =>
		SchemaHelpers.IsPrimitiveTypeName(name).Should().Be(expected);

	[Test]
	[Arguments(JsonSchemaType.String, "string")]
	[Arguments(JsonSchemaType.Number | JsonSchemaType.String, "number | string")]
	[Arguments(JsonSchemaType.Integer | JsonSchemaType.Null, "integer")]
	[Arguments(JsonSchemaType.Null, "null")]
	[Arguments(JsonSchemaType.Array, "")]
	public void GetPrimitiveTypeName_FlagCombinations_ListsThePrimitivesInOrder(JsonSchemaType type, string expected)
	{
		// the second call reads what the first one stored
		_ = SchemaHelpers.GetPrimitiveTypeName(type).Should().Be(expected);
		_ = SchemaHelpers.GetPrimitiveTypeName(type).Should().Be(expected);
	}

	[Test]
	public void GetPrimitiveTypeName_NoType_IsEmpty() => SchemaHelpers.GetPrimitiveTypeName(null).Should().BeEmpty();
}
