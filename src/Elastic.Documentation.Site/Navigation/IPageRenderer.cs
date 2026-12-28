// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

namespace Elastic.Documentation.Site.Navigation;

public interface IPageRenderer<in T>
{
	Task RenderAsync(Stream stream, T context, CancellationToken ctx = default);
}
