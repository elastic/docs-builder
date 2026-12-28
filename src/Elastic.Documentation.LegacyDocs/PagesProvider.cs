// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions;

namespace Elastic.Documentation.LegacyDocs;

public interface IPagesProvider
{
	IEnumerable<string> GetPages();
}

/// <summary>
/// Gets pages from a local checked-out elastic/built-docs repository
/// </summary>
/// <param name="gitRepositoryPath"></param>
/// <param name="fileSystem">The file system the repository is read from; the real one when omitted.</param>
public class LocalPagesProvider(string gitRepositoryPath, IFileSystem? fileSystem = null) : IPagesProvider
{
	private readonly IFileSystem _fileSystem = fileSystem ?? new FileSystem();

	public IEnumerable<string> GetPages() =>
		_fileSystem
			.Directory
			.EnumerateFiles(_fileSystem.Path.Join(gitRepositoryPath, "html", "en"), "*.html", SearchOption.AllDirectories)
			.Select(i =>
			{
				var relativePath = "/guide/"
					+ _fileSystem.Path.GetRelativePath(_fileSystem.Path.Join(gitRepositoryPath, "html"), i).Replace('\\', '/');
				return relativePath;
			});
}
