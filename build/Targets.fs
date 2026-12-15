// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

module Targets

open System
open System.IO
open System.IO.Compression
open System.Text.Json
open System.Text
open Nullean.Argh
open Nullean.Runna.Fs
open Proc.Fs
open BuildInformation

type TestSuite =
    | All = 0
    | Unit = 1
    | Integration = 2

type ParallelOptions =
    { /// Test projects to run at once. Local runs only: CI always runs them one at a time. Default: the number of cores
      Parallelism: int option }

type TestOptions =
    { /// Which tests to run. Default: unit
      Suite: TestSuite option
      /// Test projects to run at once. Local runs only: CI always runs them one at a time. Default: the number of cores
      Parallelism: int option }

/// Where a container image is published. The channel decides the tags, so nothing guesses them from the git ref.
type Channel =
    /// pr-<n> and pr-<n>-<short sha>, for an environment that runs a pull request
    | Pr = 0
    /// edge and the version, for every push to main
    | Edge = 1
    /// edge, latest and the version, for a release
    | Release = 2

type PublishContainersOptions =
    { /// Build only this image, such as docs-builder-mcp. Default: every image
      Image: string option
      /// Push the images to ghcr.io as pr, edge or release. Default: build locally and push nothing
      Channel: Channel option
      /// The pull request number. Required with --channel pr
      Pr: int option }

type ServeOptions =
    { /// Passed to docs-builder serve, such as --port 3001
      [<Rest>] Rest: string list }

[<RequireQualifiedAccess>]
type SiteTarget =
    /// npm ci for the frontend, skipped while package-lock.json is unchanged
    | Install
    /// Production frontend build
    | Build
    /// Frontend dev build with live reload
    | Watch
    /// Frontend tests (Vitest)
    | Test
    /// Frontend lint (ESLint)
    | Lint
    /// Frontend auto-format (Prettier)
    | Fmt
    /// Frontend TypeScript type check
    | Check

type Target =
    /// Clean known output locations
    | Clean
    /// Print version information
    | Version
    /// Compile the solution
    | Compile
    /// Run a clean build with the format check
    | Build
    /// Run a clean build, then the tests (--suite unit|integration|all). Default: unit
    | Test of TestOptions
    /// Alias of: test --suite unit
    | UnitTest of ParallelOptions
    /// Alias of: test --suite integration
    | Integrate of ParallelOptions
    /// Auto-fix C# formatting: dotnet curb format and cleanup
    | Fmt
    /// Run dotnet watch to build code, templates and web assets continuously
    | Watch
    /// C# format check (curb, read-only)
    | Lint
    /// Check for a clean working copy and formatting
    | PristineCheck
    /// Check the licenses of the dependencies
    | ValidateLicenses
    /// Build, test, validate the licenses; shy of publishing
    | Release
    /// Publish the binaries and the container images
    | Publish
    /// Publish the docs-builder binary
    | PublishBinaries
    /// Publish the container images (--image <name> for one of them)
    | PublishContainers of PublishContainersOptions
    /// Zip the published docs-builder and docs-journeys binaries
    | PublishZip
    /// Run the container images with --help
    | RunLocalContainer
    /// Clone, build the docs and package them into an air-gapped container
    | AirGappedBuild
    /// Run the air-gapped docs container on port 8080
    | AirGappedRun
    /// Restore the local dotnet tools, wire the git hooks, install the frontend dependencies
    | Setup
    /// Serve docs/ with live reload
    | Serve of ServeOptions
    /// Regenerate docs/cli-schema.json after changing docs-builder commands
    | Schema
    /// Copy new and changed icons from EUI main and regenerate the icons table in docs/syntax/icons.md
    | SyncEuiIcons
    /// Frontend build, test and lint (src/Elastic.Documentation.Site)
    | Site of SiteTarget

// The journeys need Chrome and a built site, so they run through `mise run journeys` and their own CI jobs, not with the unit tests.
let private isJourneyProject (project: string) = project.Contains "Journeys.Tests"

let private testProjects (suite: TestSuite) =
    let directories =
        match suite with
        | TestSuite.Unit -> [ "tests" ]
        | TestSuite.Integration -> [ "tests-integration" ]
        | TestSuite.All -> [ "tests"; "tests-integration" ]
        | other -> failwithf "Unknown test suite '%O'" other
    let projects =
        directories
        |> List.collect (fun d ->
            Directory.EnumerateFiles(Path.Combine(Paths.Root.FullName, d), "*.csproj", SearchOption.AllDirectories)
            |> Seq.filter (fun project -> not (isJourneyProject project))
            |> Seq.sort
            |> Seq.toList
        )
    if List.isEmpty projects then
        failBuild $"No test projects found under %A{directories}"
    projects

let private envVarOrNone name =
    match Environment.GetEnvironmentVariable name with
    | null | "" -> None
    | value -> Some value

// Empties a folder and keeps it, creating it when it is missing.
let private cleanDir (directory: string) =
    if Directory.Exists directory then Directory.Delete(directory, true)
    Directory.CreateDirectory directory |> ignore

let private zipFiles (workingDir: string) (zipFile: string) (files: string list) =
    if File.Exists zipFile then File.Delete zipFile
    use archive = ZipFile.Open(zipFile, ZipArchiveMode.Create)
    for file in files do
        archive.CreateEntryFromFile(file, Path.GetRelativePath(workingDir, file), CompressionLevel.Optimal) |> ignore

/// What a publish pushes, from --channel and --pr. A pull request number goes with the pr channel only.
[<RequireQualifiedAccess>]
type private Push =
    | Pr of int
    | Edge
    | Release

let private pushOf (channel: Channel option) (pr: int option) =
    match channel, pr with
    | None, None -> None
    | Some Channel.Pr, Some n -> Some (Push.Pr n)
    | Some Channel.Pr, None -> failBuild "--channel pr needs --pr <number>"
    | Some Channel.Edge, None -> Some Push.Edge
    | Some Channel.Release, None -> Some Push.Release
    | _ -> failBuild "--pr goes with --channel pr only"

// The image tags of a publish. A pr tag carries the number and never the branch name: a slash would break the docs-environments
// tag regex. A pr image has no version tag, so the canary version sequence stays the one main produces. Its second tag names the
// commit with all 40 characters of the sha. docs-environments computes that tag from the head sha of the pull request, and a short sha
// has no fixed length. A build without a channel stays local and is tagged like edge.
let private imageTags (push: Push option) (sha: string) (version: string) =
    match push with
    | Some (Push.Pr n) -> [ $"pr-%d{n}"; $"pr-%d{n}-%s{sha}" ]
    | Some Push.Release -> [ "edge"; "latest"; version ]
    | Some Push.Edge | None -> [ "edge"; version ]

let private compressibleExtensions = set [".html"; ".css"; ".js"; ".json"; ".svg"; ".xml"; ".txt"]

let private gzipCompressDirectory (directory: string) =
    // Remove stale .gz files from any previous run to avoid orphaned pairs
    Directory.EnumerateFiles(directory, "*.gz", SearchOption.AllDirectories)
    |> Seq.toArray
    |> Array.iter File.Delete

    let files =
        Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
        |> Seq.filter (fun f ->
            let ext = Path.GetExtension(f)
            not (System.String.IsNullOrEmpty ext) && compressibleExtensions.Contains(ext.ToLowerInvariant())
        )
        |> Seq.toArray

    printfn $"Compressing %d{files.Length} files in %s{directory}"

    files
    |> Array.Parallel.iter (fun file ->
        let gzPath = file + ".gz"
        use input = File.OpenRead(file)
        use output = File.Create(gzPath)
        use gzip = new GZipStream(output, CompressionLevel.SmallestSize)
        input.CopyTo(gzip)
    )

    // Replace originals with zero-byte placeholders so nginx try_files can resolve
    // paths, while gzip_static always serves the .gz version
    for file in files do
        File.Delete(file)
        File.Create(file).Dispose()

    printfn "Compression complete"

let private zipTool tool =
    let binary = match OS.Current with Windows -> $"{tool}.exe" | _ -> tool
    zipFiles
        $".artifacts/publish/{tool}/release"
        $".artifacts/publish/{tool}/release/{tool}-%s{OS.Name}-{OS.Arch}.zip"
        [
            $".artifacts/publish/{tool}/release/%s{binary}"
            $".artifacts/publish/{tool}/release/LICENSE.txt"
            $".artifacts/publish/{tool}/release/NOTICE.txt"
        ]

let private licenseFilter = @"#System\..*#"

let private containerProjects =
    [ "src/tooling/docs-builder/docs-builder.csproj", "docs-builder"
      "src/api/Elastic.Documentation.Mcp.Remote/Elastic.Documentation.Mcp.Remote.csproj", "docs-builder-mcp"
      "src/api/Elastic.Documentation.Api/Elastic.Documentation.Api.csproj", "docs-builder-api"
      "src/tooling/essc/essc.csproj", "website-search-essc"
      "src/tooling/docs-journeys/docs-journeys.csproj", "docs-builder-journeys" ]

let private siteDir = "src/Elastic.Documentation.Site"

let private svgDir = "src/Elastic.Documentation.Svg/svgs"
let private iconsPage = "docs/syntax/icons.md"
let private euiIconsDir = "packages/eui/src/components/icon/svgs"

type private IconChange =
    | Added of string
    | Updated of string

// Copies the bytes as they are, so EUI's line endings and missing final newline survive.
// Nothing local is deleted: docs still use icon names that EUI has since renamed.
let private copyChangedSvgs (source: string) (destination: string) (prefix: string) =
    Directory.EnumerateFiles(source, "*.svg")
    |> Seq.sortWith (fun a b -> String.CompareOrdinal(a, b))
    |> Seq.choose (fun file ->
        let name = prefix + Path.GetFileNameWithoutExtension file
        let target = Path.Combine(destination, Path.GetFileName file)
        let bytes = File.ReadAllBytes file
        if not (File.Exists target) then
            File.WriteAllBytes(target, bytes)
            Some (Added name)
        elif File.ReadAllBytes target <> bytes then
            File.WriteAllBytes(target, bytes)
            Some (Updated name)
        else None)
    |> Seq.toList

// Both cells are padded to the widths of the existing table: the first left-aligned, the second centred with the odd space on the left.
let private iconRow (name: string) =
    let syntax = $"`` {{icon}}`%s{name}` ``".PadRight 47
    let rendered = $"{{icon}}`%s{name}`"
    let padding = max 0 (43 - rendered.Length)
    let left = (padding + 1) / 2
    $"| %s{syntax} |%s{String(' ', left)}%s{rendered}%s{String(' ', padding - left)}|"

// The table is one row per icon file, in ordinal order. Everything around it stays as written.
let private regenerateIconsTable (page: string) (svgs: string) =
    let lines = File.ReadAllText(page).Split('\n')
    let isRow (line: string) = line.StartsWith "| `` {icon}`"
    let separator = lines |> Array.findIndex (fun line -> line.StartsWith "|:--")
    let rest = lines |> Array.skip (separator + 1) |> Array.skipWhile isRow
    let rows =
        Directory.EnumerateFiles(svgs, "*.svg")
        |> Seq.map Path.GetFileNameWithoutExtension
        |> Seq.sortWith (fun a b -> String.CompareOrdinal(a, b))
        |> Seq.map iconRow
        |> Seq.toArray
    let updated = String.Join("\n", Array.concat [ lines[..separator]; rows; rest ])
    if updated <> File.ReadAllText page then File.WriteAllText(page, updated)

let private syncSummary (commit: string) (changes: IconChange list) =
    let list title =
        changes
        |> List.choose (fun change ->
            match title, change with
            | "Added", Added name | "Updated", Updated name -> Some $"- `%s{name}`"
            | _ -> None)
    let section title =
        match list title with
        | [] -> []
        | names -> [ ""; $"**%s{title}**"; "" ] @ names
    let commitLine = $"Synced with [EUI %s{commit.Substring(0, 9)}](https://github.com/elastic/eui/commit/%s{commit})."
    String.Join("\n", commitLine :: section "Added" @ section "Updated") + "\n"

let Run (argv: string[]) =
    let app = RunnaApp<Target>("build", None)
    let skipDirtyCheck = app.Flag("--skip-dirty-check", short = "-c", desc = "Skip the clean checkout check that guards the release/publish targets")
    app.Default Build

    // One `dotnet test` call over a generated solution filter of the test projects: the Microsoft.Testing.Platform runner
    // runs the test modules in parallel and prints one summary.
    let runTests (suite: TestSuite) (parallelism: int option) = steps {
        let projects = testProjects suite
        let filter = Path.Combine(Paths.ArtifactFolder.FullName, "tests.slnf")
        Directory.CreateDirectory(Paths.ArtifactFolder.FullName) |> ignore
        let solution = Path.GetRelativePath(Paths.ArtifactFolder.FullName, Path.Combine(Paths.Root.FullName, "docs-builder.slnx"))
        let relative = projects |> List.map (fun project -> Paths.RelativePathToRoot project)
        File.WriteAllText(filter, JsonSerializer.Serialize({| solution = {| path = solution; projects = relative |} |}))
        // CI runs the test projects one at a time: its runners have 3-4 cores, and concurrent projects starve the thread pool.
        let modules =
            match envVarOrNone "CI", parallelism with
            | Some _, _ -> [ "--max-parallel-test-modules"; "1" ]
            | None, Some n -> [ "--max-parallel-test-modules"; string n ]
            | None, None -> []
        // On GitHub Actions the report extension writes annotations and a job summary for failures only. TUnit's own summary
        // would repeat it for every project, so it is always off.
        let report =
            match envVarOrNone "GITHUB_ACTIONS" with
            | Some _ -> [ "--report-gh"; "--report-gh-step-summary"; "on-failure"; "--report-gh-step-summary-sections"; "test-results" ]
            | None -> []
        env "TUNIT_DISABLE_GITHUB_REPORTER" "true"
        sh $"dotnet test --solution {filter} --no-build --no-restore -c release {modules} {report}"

        // Every test project has now run, so the run manifests are complete: a verified snapshot nobody used belongs to a deleted or renamed test.
        if suite <> TestSuite.Integration then
            let! orphans = exitCode $"dotnet snap orphans"
            if orphans <> 0 then
                failBuild "Orphaned snapshots found. Delete them with `dotnet snap orphans --delete` and commit the removal."
    }

    // npm ci runs only when package-lock.json is newer than what the last install left in node_modules.
    // Tasks that run in parallel are separate processes, and npm ci deletes node_modules, so the install holds a file lock.
    let siteInstall = steps {
        let lockFile = Path.Combine(siteDir, "package-lock.json")
        let stamp = Path.Combine(siteDir, "node_modules", ".package-lock.json")
        let stale () = not (File.Exists stamp) || File.GetLastWriteTimeUtc lockFile > File.GetLastWriteTimeUtc stamp
        if stale () then
            let rec acquire () =
                try new FileStream(Path.Combine(siteDir, ".npm-ci.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None)
                with :? IOException -> System.Threading.Thread.Sleep 500; acquire ()
            use _lock = acquire ()
            // another process may have finished the install while this one waited
            if stale () then
                use! _ = inDir siteDir
                sh $"npm ci"
    }
    let npmRun (script: string) = steps {
        do! siteInstall
        use! _ = inDir siteDir
        sh $"npm run {script}"
    }

    app.Bind <| function
        | Version -> target [] {
            printfn $"Informational version: %s{Software.Version.Informational}"
            printfn $"Semantic version: %s{Software.Version.Semantic}" }
        | Clean -> target [Version] {
            sh $"dotnet clean -c release"
            for folder in [ "package"; "release-notes"; "tests"; "docs-builder" ] do
                cleanDir (Paths.ArtifactPath folder).FullName }
        | Compile -> step [] {
            // CI sets MSBUILD_BINLOG to profile the compile. A list expands to nothing when it is empty.
            let binlog = match envVarOrNone "MSBUILD_BINLOG" with Some path -> [ $"-bl:%s{path}" ] | None -> []
            sh $"dotnet build -c release {binlog}" }
        | Build -> target [Clean; Lint; Compile] { printfn "build" }

        | Test o -> target [Compile] { do! runTests (defaultArg o.Suite TestSuite.Unit) o.Parallelism }
        | UnitTest o -> target [Compile] { do! runTests TestSuite.Unit o.Parallelism }
        | Integrate o -> target [Compile] { do! runTests TestSuite.Integration o.Parallelism }

        | Fmt -> target [] {
            sh $"dotnet curb format ."
            sh $"dotnet curb cleanup --forward" }
        | Watch -> target [] { sh $"dotnet watch --project src/tooling/docs-builder --configuration debug -- serve --watch" }

        | Lint -> target [] {
            let! code = exitCode $"dotnet curb check . --cache .artifacts/curb.cache"
            if code = 0 then printfn "No formatting violations found."
            else failBuild "Formatting violations found. Run `dotnet curb format .` to fix, or specify -c to ./build.sh to skip this check" }
        | PristineCheck -> step [] {
            if skipDirtyCheck.Value then printfn "Skip checking for clean working copy since -c is specified"
            else
                let! changes = text $"git status --porcelain"
                if changes = "" then printfn "The checkout folder does not have pending changes, proceeding"
                else failBuild "The checkout folder has pending changes, aborting. Specify -c to ./build.sh to skip this check"

            if skipDirtyCheck.Value then printfn "Skip formatting checks since -c is specified"
            else
                let! code = exitCode $"dotnet curb check . --cache .artifacts/curb.cache"
                if code = 0 then printfn "No formatting violations found."
                else failBuild "Formatting violations found. Run `dotnet curb format .` to fix, or specify -c to ./build.sh to skip this check" }
        | ValidateLicenses -> step [] {
            sh $"dotnet dotnet-project-licenses -u -t -i docs-builder.sln --use-project-assets-json --forbidden-license-types build/forbidden-license-types.json --packages-filter {licenseFilter}" }

        | Release -> command {
            requires [PristineCheck; Build]
            composes [ValidateLicenses] }
        | Publish -> command { composes [PublishBinaries; PublishContainers { Image = None; Channel = None; Pr = None }] }

        | PublishBinaries -> step [] { sh $"dotnet publish src/tooling/docs-builder/docs-builder.csproj" }
        | PublishZip -> step [] {
            for tool in [ "docs-builder"; "docs-journeys" ] do
                sh $"dotnet publish src/tooling/{tool}/{tool}.csproj"
                zipTool tool }
        | PublishContainers o -> step [] {
            let projects =
                match o.Image with
                | None -> containerProjects
                | Some image ->
                    match containerProjects |> List.filter (fun (_, name) -> name = image) with
                    | [] ->
                        let known = containerProjects |> List.map snd |> String.concat ", "
                        failBuild $"Unknown image '%s{image}'. Images: %s{known}"
                    | selected -> selected
            let push = pushOf o.Channel o.Pr
            let! sha = text $"git rev-parse HEAD"
            let labels = imageTags push (sha.Trim()) Software.Version.Semantic |> String.concat ";"
            // Nothing is pushed without a channel. DOCKER_NO_PUBLISH keeps a channel local, to print its tags.
            let publishing = push.IsSome && (envVarOrNone "DOCKER_NO_PUBLISH").IsNone
            let registry =
                if publishing then [ "-p"; "ContainerRegistry=ghcr.io"; "-p"; "ContainerUser=1001:1001" ] else []
            let baseImage = "mcr.microsoft.com/dotnet/runtime-deps:11.0-resolute-chiseled"
            // The quotes stay part of the value, as they always did.
            let tags = $"ContainerImageTags=\"%s{labels}\""
            let destination = if publishing then "pushed to ghcr.io" else "local only"
            printfn $"Tags: %s{labels} (%s{destination})"
            let digests = (Paths.ArtifactPath "digests").FullName
            Directory.CreateDirectory digests |> ignore
            for project, name in projects do
                // The build reports the digest of the manifest it made, the one the registry serves, so nothing asks the registry for it afterwards.
                let digestFile = Path.Combine(digests, $"%s{name}.txt")
                let publish =
                    sh $"dotnet publish {project} /t:PublishContainer -p DebugType=none -p ContainerBaseImage={baseImage} -p {tags} -p ContainerRepository=elastic/{name} {registry} -getProperty:GeneratedContainerDigest -getResultOutputFile:{digestFile}"
                // A push to the registry is retried; a local image is not.
                if publishing then publish |> Cmd.retry 2 else publish
                if not ((File.ReadAllText digestFile).Trim().StartsWith "sha256:") then
                    failBuild $"The build of %s{name} did not report an image digest in %s{digestFile}" }
        | RunLocalContainer -> step [] {
            sh $"docker run elastic/docs-builder:edge --help"
            sh $"docker run elastic/website-search-essc:edge --help" }
                               |> needsTool [ "docker" ]

        | AirGappedBuild -> target [] {
            let assemblyDir = Path.Combine(Paths.Root.FullName, ".artifacts", "assembly")
            if Directory.Exists assemblyDir then Directory.Delete(assemblyDir, true)

            sh $"dotnet run --project src/tooling/docs-builder -- assembler clone --environment air-gapped"
            sh $"dotnet run --project src/tooling/docs-builder -- assembler build --exporters html --environment air-gapped"
            let searchDir = Path.Combine(assemblyDir, "docs", "_search")
            if Directory.Exists searchDir then Directory.Delete(searchDir, true)

            File.WriteAllText(Path.Combine(assemblyDir, "index.html"), """<meta http-equiv="refresh" content="0;url=/docs">""")
            gzipCompressDirectory assemblyDir

            sh $"docker build -f build/air-gapped/Dockerfile --build-context content=.artifacts/assembly --build-context config=build/air-gapped -t elastic-docs-air-gapped build/air-gapped" }
                            |> needsTool [ "docker" ]
        | Setup -> target [] {
            sh $"dotnet tool restore"
            sh $"dotnet husky install"
            do! siteInstall }
        | Serve o -> target [] { sh $"dotnet run --project src/tooling/docs-builder -- serve {o.Rest}" }
        | Schema -> target [] {
            // Written as captured: Cmd.toFile would add a trailing newline that the file has never had.
            let! json = text $"dotnet run --project src/tooling/docs-builder -- __schema"
            File.WriteAllText("docs/cli-schema.json", json) }
        | SyncEuiIcons -> target [] {
            let clone = (Paths.ArtifactPath "eui").FullName
            cleanDir clone
            sh $"git clone --depth 1 --filter=blob:none --sparse https://github.com/elastic/eui {clone}"
            sh $"git -C {clone} sparse-checkout set {euiIconsDir}"
            let! commit = text $"git -C {clone} rev-parse HEAD"
            let source = Path.Combine(clone, euiIconsDir)
            let changes =
                copyChangedSvgs source svgDir ""
                @ copyChangedSvgs (Path.Combine(source, "tokens")) (Path.Combine(svgDir, "tokens")) "tokens/"
            regenerateIconsTable iconsPage svgDir
            // The workflow reads this for the pull request body.
            File.WriteAllText((Paths.ArtifactPath "eui-icons-summary.md").FullName, syncSummary (commit.Trim()) changes)
            printfn $"Added or updated %d{List.length changes} icons from EUI %s{commit.Trim()}" }

        | Site SiteTarget.Install -> target [] { do! siteInstall }
        | Site SiteTarget.Build -> target [] { do! npmRun "build" }
        | Site SiteTarget.Watch -> target [] { do! npmRun "watch" }
        | Site SiteTarget.Test -> target [] { do! npmRun "test" }
        | Site SiteTarget.Lint -> target [] { do! npmRun "lint" }
        | Site SiteTarget.Fmt -> target [] { do! npmRun "fmt:write" }
        | Site SiteTarget.Check -> target [] { do! npmRun "compile:check" }


        | AirGappedRun -> target [] {
            printfn "Running at http://localhost:8080"
            sh $"docker run -p 127.0.0.1:8080:8080 elastic-docs-air-gapped" }
                          |> needsTool [ "docker" ]

    // Runna only hands over the option once the Compile dependency has run, so check the value here to fail a typo fast.
    // Enum.TryParse also accepts numbers and comma lists, so compare with the declared names.
    let isSuite (value: string) =
        Enum.GetNames<TestSuite>() |> Array.exists (fun name -> name.Equals(value, StringComparison.OrdinalIgnoreCase))
    argv
    |> Array.tryFindIndex (fun a -> a = "--suite")
    |> Option.bind (fun i -> Array.tryItem (i + 1) argv)
    |> Option.iter (fun suite ->
        if not (isSuite suite) then
            let names = String.Join(", ", Enum.GetNames<TestSuite>() |> Array.map _.ToLowerInvariant())
            eprintfn "Unknown test suite '%s', expected one of: %s" suite names
            exit 2)

    app.RunAsync(argv).GetAwaiter().GetResult()
