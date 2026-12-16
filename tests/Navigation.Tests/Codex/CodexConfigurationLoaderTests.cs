// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions;
using System.IO.Abstractions.TestingHelpers;
using AwesomeAssertions;
using Elastic.Codex;
using Elastic.Documentation.Codex;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.FileSystems;
using FakeItEasy;

namespace Elastic.Documentation.Navigation.Tests.Codex;

public class CodexConfigurationLoaderTests()
{
	private const string ValidConfig = """
		environment: internal
		site_prefix: /
		groups: []
		""";

	private static readonly string ConfigPath = Path.Join(Paths.WorkingDirectoryRoot.FullName, "codex.yml");

	private CheckoutsFileSystem ScopedFs(MockFileSystem mockFs) => CheckoutsFileSystem.FromWorkingDirectory(mockFs);

	private TestDiagnosticsCollector Collector() => new();

	// The commands' shape: report the findings, then continue only with a loaded configuration.
	private static bool LoadForPublish(
		IFileInfo file,
		string path,
		IDiagnosticsCollector collector,
		out CodexConfiguration config,
		out string environment
	)
	{
		config = default!;
		environment = string.Empty;
		if (CodexConfigurationLoader.LoadForPublish(file, path).ReportGlobally(collector) is not Loaded<PublishedCodexConfiguration> loaded)
			return false;
		config = loaded.Value.Configuration;
		environment = config.Environment!;
		return true;
	}

	private static bool Load(IFileInfo file, string path, IDiagnosticsCollector collector, out CodexConfiguration config)
	{
		config = default!;
		if (CodexConfigurationLoader.Load(file, path).ReportGlobally(collector) is not Loaded<CodexConfiguration> loaded)
			return false;
		config = loaded.Value;
		return true;
	}

	private sealed class DisposalTrackingStream(byte[] content) : MemoryStream(content)
	{
		public bool Disposed { get; private set; }

		protected override void Dispose(bool disposing)
		{
			Disposed = true;
			base.Dispose(disposing);
		}
	}

	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public void Load_ClosesTheFileItOpened(bool readSucceeds)
	{
		var stream = new DisposalTrackingStream(System.Text.Encoding.UTF8.GetBytes(ValidConfig));
		var configFile = A.Fake<IFileInfo>();
		_ = A.CallTo(() => configFile.Exists).Returns(true);
		_ = A.CallTo(() => configFile.OpenText()).ReturnsLazily(() => new StreamReader(readSucceeds ? stream : new ThrowingStream(stream)));

		_ = CodexConfigurationLoader.Load(configFile, ConfigPath);

		stream.Disposed.Should().BeTrue();
	}

	private sealed class ThrowingStream(Stream inner) : Stream
	{
		public override bool CanRead => true;
		public override bool CanSeek => false;
		public override bool CanWrite => false;
		public override long Length => inner.Length;
		public override long Position { get => inner.Position; set => throw new NotSupportedException(); }
		public override void Flush() { }
		public override int Read(byte[] buffer, int offset, int count) => throw new IOException("disk");
		public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
		public override void SetLength(long value) => throw new NotSupportedException();
		public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

		protected override void Dispose(bool disposing)
		{
			if (disposing)
				inner.Dispose();
			base.Dispose(disposing);
		}
	}

	[Test]
	public void TryLoad_FileNotFound_ReturnsFalseWithError()
	{
		var fs = ScopedFs(new MockFileSystem());
		var configFile = fs.FileInfo.New(ConfigPath);
		var collector = Collector();

		var result = LoadForPublish(configFile, ConfigPath, collector, out _, out _);

		result.Should().BeFalse();
		collector.Errors.Should().Be(1);
		collector.Diagnostics.Should().ContainSingle(d => d.Message.Contains("not found"));
	}

	[Test]
	public void TryLoad_MissingEnvironmentField_ReturnsFalseWithError()
	{
		var mockFs = new MockFileSystem(new Dictionary<string, MockFileData>
		{
			{ ConfigPath, new MockFileData("site_prefix: /\ngroups: []") }
		});
		var fs = ScopedFs(mockFs);
		var configFile = fs.FileInfo.New(ConfigPath);
		var collector = Collector();

		var result = LoadForPublish(configFile, ConfigPath, collector, out _, out _);

		result.Should().BeFalse();
		collector.Errors.Should().Be(1);
		collector.Diagnostics.Should().ContainSingle(d => d.Message.Contains("environment"));
	}

	[Test]
	public void TryLoad_ValidConfig_ReturnsTrueAndEnvironment()
	{
		var mockFs = new MockFileSystem(new Dictionary<string, MockFileData> { { ConfigPath, new MockFileData(ValidConfig) } });
		var fs = ScopedFs(mockFs);
		var configFile = fs.FileInfo.New(ConfigPath);
		var collector = Collector();

		var result = LoadForPublish(configFile, ConfigPath, collector, out var config, out var environment);

		result.Should().BeTrue();
		collector.Errors.Should().Be(0);
		config.Should().NotBeNull();
		environment.Should().Be("internal");
	}

	[Test]
	public void TryLoad_NoEnvironmentRequired_LoadsSuccessfullyWithoutEnvironment()
	{
		var mockFs = new MockFileSystem(new Dictionary<string, MockFileData>
		{
			{ ConfigPath, new MockFileData("site_prefix: /\ngroups: []") }
		});
		var fs = ScopedFs(mockFs);
		var configFile = fs.FileInfo.New(ConfigPath);
		var collector = Collector();

		var result = Load(configFile, ConfigPath, collector, out var config);

		result.Should().BeTrue();
		collector.Errors.Should().Be(0);
		config.Should().NotBeNull();
	}

	[Test]
	public void TryLoad_ScopedFileSystemOutOfScope_ReturnsFalseWithError()
	{
		// Simulate the real bug: config lives outside the scoped filesystem.
		// ScopedFileInfo.Exists returns true (unguarded), but OpenText throws.
		// TryLoad must catch that and emit a visible error instead of propagating.
		var outsidePath = Path.Join(Path.GetTempPath(), "codex.yml");
		var mockFs = new MockFileSystem(new Dictionary<string, MockFileData> { { outsidePath, new MockFileData(ValidConfig) } });
		// Scope the FS only to the working dir — the outsidePath is outside it
		var fs = ScopedFs(mockFs);
		var configFile = fs.FileInfo.New(outsidePath);
		var collector = Collector();

		var result = LoadForPublish(configFile, outsidePath, collector, out _, out _);

		result.Should().BeFalse();
		collector.Errors.Should().Be(1);
	}
}
