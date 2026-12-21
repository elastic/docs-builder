// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions;
using Elastic.Documentation.Catalog;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Configuration.Versions;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.FileSystems;
using Elastic.Documentation.Versions;

namespace Elastic.Documentation.Fakes;

/// <summary>A build context with the configuration of a fake world, for what only needs to borrow one: the style guide samples and the static assets.</summary>
public static class FakeBuildContext
{
	public static BuildContext Create()
	{
		var fileSystem = new FileSystem();
		var invocation = fileSystem.DirectoryInfo.New(Paths.WorkingDirectoryRoot.FullName);
		var systems = VersioningSystemId
			.GetWellKnown()
			.Where(id => id != VersioningSystemId.None)
			.ToDictionary(
				id => id,
				id => new VersioningSystem { Id = id, Current = new SemVersion(9, 0, 0), Base = new SemVersion(9, 0, 0) }
			);
		var versions = new VersioningSystemCatalog { VersioningSystems = systems };
		return new BuildContext(
			new DiagnosticsCollector([]),
			DocumentationFileSystem.Resolve(invocation),
			FakeConfiguration.CreateContext(fileSystem, versions)
		);
	}
}
