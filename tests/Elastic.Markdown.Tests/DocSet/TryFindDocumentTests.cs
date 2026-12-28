// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;

namespace Elastic.Markdown.Tests.DocSet;

public class TryFindDocumentTests() : NavigationTestsBase()
{
	[Test]
	public void TryFindDocument_FileOfTheSet_FindsItEveryTime()
	{
		var set = Generator.DocumentationSet;
		var file = set.MarkdownFiles.First();

		set.TryFindDocument(file.SourceFile).Should().BeSameAs(file);
		set.TryFindDocument(file.SourceFile).Should().BeSameAs(file);
	}

	[Test]
	public void TryFindDocument_FileOutsideTheSet_FindsNothing()
	{
		var set = Generator.DocumentationSet;
		var outside = set.Context.WriteFileSystem.FileInfo.New(Path.Join(set.Context.OutputDirectory.FullName, "api", "description.md"));

		set.TryFindDocument(outside).Should().BeNull();
		set.TryFindDocument(outside).Should().BeNull();
	}
}
