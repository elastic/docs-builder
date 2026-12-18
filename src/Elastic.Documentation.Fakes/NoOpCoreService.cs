// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Text.Json.Serialization.Metadata;
using Actions.Core;
using Actions.Core.Services;
using Actions.Core.Summaries;

namespace Elastic.Documentation.Fakes;

/// <summary>
/// A no-op implementation of ICoreService for testing.
/// </summary>
#pragma warning disable IDE0060 // Remove unused parameter - required by interface
internal sealed class NoOpCoreService : ICoreService
{
	public string GetInput(string name, InputOptions? options) => string.Empty;
	public string[] GetMultilineInput(string name, InputOptions? options = null) => [];
	public bool GetBoolInput(string name, InputOptions? options = null) => false;
	public ValueTask SetOutputAsync<T>(string name, T value, JsonTypeInfo<T>? typeInfo = null) => ValueTask.CompletedTask;
	public ValueTask ExportVariableAsync(string name, string value) => ValueTask.CompletedTask;
	public void SetSecret(string secret) { }
	public ValueTask AddPathAsync(string inputPath) => ValueTask.CompletedTask;
	public void SetFailed(string message) { }
	public void SetCommandEcho(bool enabled) { }
	public void WriteDebug(string message) { }
	public void WriteError(string message, AnnotationProperties? properties = null) { }
	public void WriteWarning(string message, AnnotationProperties? properties = null) { }
	public void WriteNotice(string message, AnnotationProperties? properties = null) { }
	public void WriteInfo(string message) { }
	public void StartGroup(string name) { }
	public void EndGroup() { }
	public ValueTask<T> GroupAsync<T>(string name, Func<ValueTask<T>> action) => action();
	public ValueTask SaveStateAsync<T>(string name, T value, JsonTypeInfo<T>? typeInfo = null) => ValueTask.CompletedTask;
	public string GetState(string name) => string.Empty;
	public Summary Summary { get; } = new();
	public bool IsDebug => false;
}
#pragma warning restore IDE0060
