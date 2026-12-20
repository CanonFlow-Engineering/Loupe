namespace Loupe.Extract.FSharp

open System
open System.Collections.Generic
open System.Diagnostics
open System.IO
open System.Text.Json
open System.Text.RegularExpressions
open System.Xml.Linq
open Tomlyn
open Tomlyn.Model
open Loupe.Core
open Loupe.Extract.CSharp

/// Polyglot CanonFlow workspace scanner: combines F# FCS, C# 15 Roslyn, SqlHydra TOML, NoSqlHydra JSON,
/// Flyway/DuckDB SQL scripts, Hallmark workflows, Assay boundary policies, Rust Cargo.toml, and TypeScript/Web packages.
module WorkspaceScanner =

    let private isExcludedDir (path: string) =
        let norm = path.Replace('\\', '/')
        norm.Contains("/obj/")
        || norm.Contains("/bin/")
        || norm.Contains("/node_modules/")
        || norm.Contains("/.git/")
        || norm.Contains("/.loupe/")
        || norm.Contains("/.archify/")
        || norm.Contains("/target/")
        || norm.Contains("/artifacts/")

    let private runGit (workDir: string) (args: string list) : string option =
        try
            let psi = ProcessStartInfo("git", RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, WorkingDirectory = workDir)
            for a in args do psi.ArgumentList.Add a
            use proc = Process.Start(psi)
            if isNull proc then None
            else
                let stdout = proc.StandardOutput.ReadToEnd()
                proc.WaitForExit(4000) |> ignore
                if proc.ExitCode = 0 then Some(stdout.Trim()) else None
        with _ -> None

    let private tryDiscoverGitMetadata (targetDir: string) : GitRepoMetadata option =
        match runGit targetDir [ "rev-parse"; "--show-toplevel" ] with
        | None -> None
        | Some topLevel ->
            let root = Path.GetFullPath(topLevel)
            let headOpt =
                runGit root [ "rev-parse"; "HEAD" ]
                |> Option.filter (fun s -> s.Length = 40)
            let remoteOpt =
                runGit root [ "config"; "--get"; "remote.origin.url" ]
                |> Option.orElseWith (fun () -> runGit root [ "config"; "--get"; "remote.forgejo.url" ])
                |> Option.filter (String.IsNullOrWhiteSpace >> not)
            let committed =
                match headOpt with
                | Some sha ->
                    match runGit root [ "ls-tree"; "-r"; "--name-only"; sha ] with
                    | Some lines ->
                        lines.Split([| '\r'; '\n' |], StringSplitOptions.RemoveEmptyEntries)
                        |> Array.map (fun s -> s.Trim().Replace('\\', '/'))
                        |> Set.ofArray
                    | None -> Set.empty
                | None -> Set.empty
            Some
                { RootPath = root
                  RemoteUrl = remoteOpt
                  HeadRevision = headOpt
                  CommittedPaths = committed }

    let private discoverSolutionProjects (targetPath: string) : (string * string list * string list) =
        let full = Path.GetFullPath(targetPath)
        if File.Exists full then
            let baseDir = Path.GetDirectoryName(full)
            if full.EndsWith(".fsproj", StringComparison.OrdinalIgnoreCase) then
                (baseDir, [ full ], [])
            elif full.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) then
                (baseDir, [], [ full ])
            elif full.EndsWith(".slnx", StringComparison.OrdinalIgnoreCase) then
                let xdoc = XDocument.Load(full)
                let allProjs =
                    xdoc.Descendants()
                    |> Seq.filter (fun e -> e.Name.LocalName = "Project")
                    |> Seq.choose (fun e ->
                        let attr = e.Attribute(XName.Get("Path"))
                        if isNull attr then None
                        else
                            let p = Path.GetFullPath(Path.Combine(baseDir, attr.Value.Replace('\\', Path.DirectorySeparatorChar)))
                            if File.Exists p then Some p else None)
                    |> Seq.distinct
                    |> Seq.toList
                let fs = allProjs |> List.filter (fun p -> p.EndsWith(".fsproj", StringComparison.OrdinalIgnoreCase))
                let cs = allProjs |> List.filter (fun p -> p.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
                (baseDir, fs, cs)
            elif full.EndsWith(".sln", StringComparison.OrdinalIgnoreCase) then
                let rx = Regex("^\\s*Project\\(\"[^\"]+\"\\)\\s*=\\s*\"[^\"]+\",\\s*\"([^\"]+\\.(?:fs|cs)proj)\"", RegexOptions.IgnoreCase)
                let allProjs =
                    File.ReadLines(full)
                    |> Seq.choose (fun line ->
                        let m = rx.Match(line)
                        if m.Success then
                            let p = Path.GetFullPath(Path.Combine(baseDir, m.Groups.[1].Value.Replace('\\', Path.DirectorySeparatorChar)))
                            if File.Exists p then Some p else None
                        else None)
                    |> Seq.distinct
                    |> Seq.toList
                let fs = allProjs |> List.filter (fun p -> p.EndsWith(".fsproj", StringComparison.OrdinalIgnoreCase))
                let cs = allProjs |> List.filter (fun p -> p.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
                (baseDir, fs, cs)
            else
                (baseDir, [], [])
        elif Directory.Exists full then
            // Prefer a root .slnx or .sln if present so frozen/historical subdirectories aren't mixed accidentally
            let rootSlnx = Directory.GetFiles(full, "*.slnx", SearchOption.TopDirectoryOnly) |> Array.sort
            let rootSln = Directory.GetFiles(full, "*.sln", SearchOption.TopDirectoryOnly) |> Array.sort
            if rootSlnx.Length = 1 then
                let (_, fs, cs) =
                    let xdoc = XDocument.Load(rootSlnx.[0])
                    let allProjs =
                        xdoc.Descendants()
                        |> Seq.filter (fun e -> e.Name.LocalName = "Project")
                        |> Seq.choose (fun e ->
                            let attr = e.Attribute(XName.Get("Path"))
                            if isNull attr then None
                            else
                                let p = Path.GetFullPath(Path.Combine(full, attr.Value.Replace('\\', Path.DirectorySeparatorChar)))
                                if File.Exists p then Some p else None)
                        |> Seq.distinct
                        |> Seq.toList
                    (full,
                     allProjs |> List.filter (fun p -> p.EndsWith(".fsproj", StringComparison.OrdinalIgnoreCase)),
                     allProjs |> List.filter (fun p -> p.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)))
                (full, fs, cs)
            elif rootSln.Length = 1 then
                let rx = Regex("^\\s*Project\\(\"[^\"]+\"\\)\\s*=\\s*\"[^\"]+\",\\s*\"([^\"]+\\.(?:fs|cs)proj)\"", RegexOptions.IgnoreCase)
                let allProjs =
                    File.ReadLines(rootSln.[0])
                    |> Seq.choose (fun line ->
                        let m = rx.Match(line)
                        if m.Success then
                            let p = Path.GetFullPath(Path.Combine(full, m.Groups.[1].Value.Replace('\\', Path.DirectorySeparatorChar)))
                            if File.Exists p then Some p else None
                        else None)
                    |> Seq.distinct
                    |> Seq.toList
                (full,
                 allProjs |> List.filter (fun p -> p.EndsWith(".fsproj", StringComparison.OrdinalIgnoreCase)),
                 allProjs |> List.filter (fun p -> p.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)))
            else
                let fs =
                    Directory.GetFiles(full, "*.fsproj", SearchOption.AllDirectories)
                    |> Array.filter (not << isExcludedDir)
                    |> Array.sort
                    |> Array.toList
                let cs =
                    Directory.GetFiles(full, "*.csproj", SearchOption.AllDirectories)
                    |> Array.filter (not << isExcludedDir)
                    |> Array.sort
                    |> Array.toList
                (full, fs, cs)
        else
            (full, [], [])

    let private parseAssayBoundaryConfigs (workspaceRoot: string) : (Set<string> * Set<string> * (string * string) list) =
        let corePaths = HashSet<string>(StringComparer.OrdinalIgnoreCase)
        let shellPaths = HashSet<string>(StringComparer.OrdinalIgnoreCase)
        let summaries = ResizeArray<string * string>()

        let normalizeRel (baseDir: string) (p: string) =
            let full = Path.GetFullPath(Path.Combine(baseDir, p.Replace('\\', Path.DirectorySeparatorChar)))
            Path.GetRelativePath(workspaceRoot, full).Replace('\\', '/')

        if Directory.Exists workspaceRoot then
            let fsAssayFiles =
                Directory.GetFiles(workspaceRoot, ".fsassayrc", SearchOption.AllDirectories)
                |> Array.filter (not << isExcludedDir)
            for rc in fsAssayFiles do
                try
                    let dir = Path.GetDirectoryName(rc)
                    use doc = JsonDocument.Parse(File.ReadAllBytes(rc))
                    let root = doc.RootElement
                    let mutable cp = Unchecked.defaultof<JsonElement>
                    if root.TryGetProperty("coreProjects", &cp) && cp.ValueKind = JsonValueKind.Array then
                        for item in cp.EnumerateArray() do
                            if item.ValueKind = JsonValueKind.String then
                                corePaths.Add(normalizeRel dir (item.GetString())) |> ignore
                    let mutable sp = Unchecked.defaultof<JsonElement>
                    if root.TryGetProperty("shellProjects", &sp) && sp.ValueKind = JsonValueKind.Array then
                        for item in sp.EnumerateArray() do
                            if item.ValueKind = JsonValueKind.String then
                                shellPaths.Add(normalizeRel dir (item.GetString())) |> ignore
                    summaries.Add("FsAssay", Path.GetRelativePath(workspaceRoot, rc))
                with _ -> ()

            let csAssayFiles =
                Directory.GetFiles(workspaceRoot, ".csassay*.json", SearchOption.AllDirectories)
                |> Array.filter (not << isExcludedDir)
            for cfg in csAssayFiles do
                try
                    let dir = Path.GetDirectoryName(cfg)
                    use doc = JsonDocument.Parse(File.ReadAllBytes(cfg))
                    let mutable bnd = Unchecked.defaultof<JsonElement>
                    if doc.RootElement.TryGetProperty("boundaries", &bnd) && bnd.ValueKind = JsonValueKind.Object then
                        let mutable cp = Unchecked.defaultof<JsonElement>
                        if bnd.TryGetProperty("coreProjects", &cp) && cp.ValueKind = JsonValueKind.Array then
                            for item in cp.EnumerateArray() do
                                if item.ValueKind = JsonValueKind.String then
                                    corePaths.Add(normalizeRel dir (item.GetString())) |> ignore
                        let mutable sp = Unchecked.defaultof<JsonElement>
                        if bnd.TryGetProperty("shellProjects", &sp) && sp.ValueKind = JsonValueKind.Array then
                            for item in sp.EnumerateArray() do
                                if item.ValueKind = JsonValueKind.String then
                                    shellPaths.Add(normalizeRel dir (item.GetString())) |> ignore
                    summaries.Add("CsAssay", Path.GetRelativePath(workspaceRoot, cfg))
                with _ -> ()

        (corePaths |> Set.ofSeq, shellPaths |> Set.ofSeq, summaries |> Seq.toList)

    let private parseSqlHydraTomlConfigs (workspaceRoot: string) : Map<string, StoreKind> =
        if not (Directory.Exists workspaceRoot) then Map.empty
        else
            Directory.GetFiles(workspaceRoot, "sqlhydra*.toml", SearchOption.AllDirectories)
            |> Array.filter (not << isExcludedDir)
            |> Array.choose (fun tomlFile ->
                try
                    let model = Toml.ToModel(File.ReadAllText(tomlFile))
                    let nsOpt =
                        if model.ContainsKey("general") then
                            match model.["general"] with
                            | :? TomlTable as gen when gen.ContainsKey("namespace") -> Some(string gen.["namespace"])
                            | _ -> None
                        else None
                    let readerOpt =
                        if model.ContainsKey("readers") then
                            match model.["readers"] with
                            | :? TomlTable as rdr when rdr.ContainsKey("reader_type") -> Some(string rdr.["reader_type"])
                            | _ -> None
                        else None
                    let fileNameLow = Path.GetFileName(tomlFile).ToLowerInvariant()
                    let store =
                        match readerOpt with
                        | Some r when r.Contains("DuckDB", StringComparison.OrdinalIgnoreCase) -> DuckDb
                        | Some r when r.Contains("Sqlite", StringComparison.OrdinalIgnoreCase) -> Sqlite
                        | _ when fileNameLow.Contains("duckdb") -> DuckDb
                        | _ when fileNameLow.Contains("sqlite") -> Sqlite
                        | _ -> Postgres
                    nsOpt |> Option.map (fun ns -> (ns, store))
                with _ -> None)
            |> Map.ofArray

    let private scanSqlAndArtifactFiles
        (workspaceRoot: string)
        (firstProjIdOpt: string option)
        : (ProjectFact list * EndpointFact list * DataResourceFact list * DataAccessFact list) =
        if not (Directory.Exists workspaceRoot) then ([], [], [], [])
        else
            let polyglotProjects = ResizeArray<ProjectFact>()
            let extraEndpoints = ResizeArray<EndpointFact>()
            let extraResources = ResizeArray<DataResourceFact>()
            let extraAccesses = ResizeArray<DataAccessFact>()

            // 1. Scan .sql files (Flyway V1__*.sql, DuckDB etl.sql / nostro_recon.sql, schema.sql)
            let sqlFiles =
                Directory.GetFiles(workspaceRoot, "*.sql", SearchOption.AllDirectories)
                |> Array.filter (not << isExcludedDir)
                |> Array.truncate 24

            for sqlFile in sqlFiles do
                try
                    let rel = Path.GetRelativePath(workspaceRoot, sqlFile).Replace('\\', '/')
                    let sqlText = File.ReadAllText(sqlFile)
                    let span = SourceSpan.normalize rel 1 (max 1 (sqlText.Split('\n').Length)) (Path.GetFileName(sqlFile))
                    let lowRel = rel.ToLowerInvariant()
                    let isDuckSql =
                        lowRel.Contains("duckdb")
                        || lowRel.Contains("etl.sql")
                        || lowRel.Contains("recon.sql")
                        || sqlText.Contains("read_parquet", StringComparison.OrdinalIgnoreCase)
                        || sqlText.Contains("read_json", StringComparison.OrdinalIgnoreCase)
                    let store = if isDuckSql then DuckDb else Postgres
                    let parsed = SqlParser.parseSqlText "public" sqlText
                    for (s, t, cols, isOutbox) in parsed.CreatedTables do
                        let resId = Grouping.sanitizeId "tbl" (s + "_" + t)
                        extraResources.Add
                            { Id = resId
                              Store = store
                              DisplayName = if s = "public" then t else s + "." + t
                              DomainTag = s
                              Detail = RelationalTable(s, t, cols, isOutbox)
                              Grade = Declared
                              Span = span }
                    for (pq, pqOp) in parsed.ParquetDatasets do
                        let resId = Grouping.sanitizeId "duck" pq
                        extraResources.Add
                            { Id = resId
                              Store = DuckDb
                              DisplayName = pq
                              DomainTag = "duckdb"
                              Detail = DuckDbDataset(pq, "Parquet", [])
                              Grade = Declared
                              Span = span }
                        match firstProjIdOpt with
                        | Some pid ->
                            extraAccesses.Add
                                { CallerProjectId = pid
                                  CallerSymbol = Path.GetFileName(sqlFile)
                                  ResourceId = resId
                                  Operation = pqOp
                                  PayloadType = Some "DuckDB SQL script"
                                  Grade = Declared
                                  TransactionalNote = None
                                  Span = span }
                        | None -> ()
                with _ -> ()

            // 2. Scan NoSqlHydra JSON contracts (`"index"` / `"keyPrefix"` / `"topic"` + `"mappings"`)
            let jsonFiles =
                Directory.GetFiles(workspaceRoot, "*.json", SearchOption.AllDirectories)
                |> Array.filter (fun f ->
                    not (isExcludedDir f)
                    && not (f.EndsWith("packages.lock.json", StringComparison.OrdinalIgnoreCase))
                    && not (f.EndsWith("package-lock.json", StringComparison.OrdinalIgnoreCase))
                    && not (f.EndsWith("global.json", StringComparison.OrdinalIgnoreCase)))
                |> Array.truncate 40

            for jf in jsonFiles do
                try
                    let info = FileInfo(jf)
                    if info.Length < 256_000L then
                        use doc = JsonDocument.Parse(File.ReadAllBytes(jf))
                        let root = doc.RootElement
                        if root.ValueKind = JsonValueKind.Object then
                            let rel = Path.GetRelativePath(workspaceRoot, jf).Replace('\\', '/')
                            let span = SourceSpan.normalize rel 1 20 (Path.GetFileName(jf))

                            let mutable mappingsEl = Unchecked.defaultof<JsonElement>
                            if root.TryGetProperty("mappings", &mappingsEl) then
                                let mutable idxEl = Unchecked.defaultof<JsonElement>
                                if root.TryGetProperty("index", &idxEl) && idxEl.ValueKind = JsonValueKind.String then
                                    let idx = idxEl.GetString()
                                    extraResources.Add
                                        { Id = Grouping.sanitizeId "os" idx
                                          Store = OpenSearch
                                          DisplayName = idx
                                          DomainTag = "opensearch"
                                          Detail = OpenSearchIndex(idx, false, None, None, [])
                                          Grade = Declared
                                          Span = span }
                                let mutable kpEl = Unchecked.defaultof<JsonElement>
                                if root.TryGetProperty("keyPrefix", &kpEl) && kpEl.ValueKind = JsonValueKind.String then
                                    let kp = kpEl.GetString()
                                    extraResources.Add
                                        { Id = Grouping.sanitizeId "valkey" kp
                                          Store = Valkey
                                          DisplayName = kp
                                          DomainTag = "valkey"
                                          Detail = ValkeyKeyspace(kp, "NoSqlHydra Contract", None)
                                          Grade = Declared
                                          Span = span }
                                let mutable tpEl = Unchecked.defaultof<JsonElement>
                                if root.TryGetProperty("topic", &tpEl) && tpEl.ValueKind = JsonValueKind.String then
                                    let tp = tpEl.GetString()
                                    extraResources.Add
                                        { Id = Grouping.sanitizeId "kafka" tp
                                          Store = Kafka
                                          DisplayName = tp
                                          DomainTag = "kafka"
                                          Detail = KafkaTopic(tp, [])
                                          Grade = Declared
                                          Span = span }
                with _ -> ()

            // 3. Scan polyglot siblings: Rust `Cargo.toml` (e.g. Hallmark Rust Operator CLI!) and TypeScript `package.json` (`GSTFlow/playground`, `VERA/cement-ops-a2ui`)
            let cargoFiles =
                Directory.GetFiles(workspaceRoot, "Cargo.toml", SearchOption.AllDirectories)
                |> Array.filter (not << isExcludedDir)
                |> Array.truncate 4

            for cargo in cargoFiles do
                try
                    let dir = Path.GetDirectoryName(cargo)
                    let rel = Path.GetRelativePath(workspaceRoot, cargo).Replace('\\', '/')
                    let model = Toml.ToModel(File.ReadAllText(cargo))
                    if model.ContainsKey("package") then
                        match model.["package"] with
                        | :? TomlTable as pkg when pkg.ContainsKey("name") ->
                            let crateName = string pkg.["name"]
                            let rsFiles =
                                if Directory.Exists(Path.Combine(dir, "src")) then
                                    Directory.GetFiles(Path.Combine(dir, "src"), "*.rs", SearchOption.AllDirectories)
                                else [||]
                            let loc =
                                rsFiles |> Array.sumBy (fun f -> try File.ReadLines(f) |> Seq.length with _ -> 0)
                            let pid = Grouping.sanitizeId "rust" crateName
                            let isCli = rsFiles |> Array.exists (fun f -> Path.GetFileName(f) = "main.rs")
                            polyglotProjects.Add
                                { Id = pid
                                  Name = crateName + " (Rust)"
                                  RelativePath = rel
                                  Language = Rust
                                  Role = if isCli then EntrySurface else FunctionalCore
                                  TargetFrameworks = [ "rust-2021" ]
                                  ProjectReferences =
                                    // Link Rust operator CLI to F# worker CLI if present in workspace
                                    match firstProjIdOpt with
                                    | Some _ when isCli -> [ "cli/Hallmark.Cli.fsproj" ]
                                    | _ -> []
                                  PackageReferences = []
                                  FileCount = rsFiles.Length
                                  LinesOfCode = loc
                                  BoundaryOrigin = "Cargo.toml" }
                            if isCli then
                                extraEndpoints.Add
                                    { Id = Grouping.sanitizeId "cli" (crateName + "_rust_cli")
                                      ProjectId = pid
                                      OwnerSymbol = crateName
                                      Kind = CliCommand(crateName + " operator CLI")
                                      Summary = "Rust native operator CLI"
                                      HandlerDependencies = []
                                      Span = SourceSpan.normalize rel 1 15 crateName }
                        | _ -> ()
                with _ -> ()

            let pkgJsonFiles =
                Directory.GetFiles(workspaceRoot, "package.json", SearchOption.AllDirectories)
                |> Array.filter (not << isExcludedDir)
                |> Array.truncate 4

            for pj in pkgJsonFiles do
                try
                    let dir = Path.GetDirectoryName(pj)
                    let rel = Path.GetRelativePath(workspaceRoot, pj).Replace('\\', '/')
                    use doc = JsonDocument.Parse(File.ReadAllBytes(pj))
                    let mutable nameEl = Unchecked.defaultof<JsonElement>
                    let pkgName =
                        if doc.RootElement.TryGetProperty("name", &nameEl) && nameEl.ValueKind = JsonValueKind.String then
                            nameEl.GetString()
                        else Path.GetFileName(dir)
                    let tsFiles =
                        if Directory.Exists(Path.Combine(dir, "src")) then
                            Directory.GetFiles(Path.Combine(dir, "src"), "*.ts*", SearchOption.AllDirectories)
                        else [||]
                    if tsFiles.Length > 0 then
                        let loc = tsFiles |> Array.sumBy (fun f -> try File.ReadLines(f) |> Seq.length with _ -> 0)
                        let pid = Grouping.sanitizeId "web" pkgName
                        let rawText = File.ReadAllText(pj)
                        let fw =
                            if rawText.Contains("@a2ui/lit") then "A2UI v1.0 / Lit"
                            elif rawText.Contains("react") then "React / Vite"
                            else "TypeScript Web"
                        polyglotProjects.Add
                            { Id = pid
                              Name = pkgName + " (TS)"
                              RelativePath = rel
                              Language = TypeScript
                              Role = EntrySurface
                              TargetFrameworks = [ "es2022" ]
                              ProjectReferences = []
                              PackageReferences = [ fw ]
                              FileCount = tsFiles.Length
                              LinesOfCode = loc
                              BoundaryOrigin = "package.json" }
                        extraEndpoints.Add
                            { Id = Grouping.sanitizeId "web" (pkgName + "_ui")
                              ProjectId = pid
                              OwnerSymbol = pkgName
                              Kind = WebSurface(fw, pkgName)
                              Summary = fw + " interactive web workbench"
                              HandlerDependencies = []
                              Span = SourceSpan.normalize rel 1 15 pkgName }
                with _ -> ()

            (polyglotProjects |> Seq.toList,
             extraEndpoints |> Seq.toList,
             extraResources |> Seq.toList,
             extraAccesses |> Seq.toList)

    let scanWorkspace (targetPath: string) (explicitTitle: string option) : WorkspaceFacts =
        let fullTarget = Path.GetFullPath(targetPath)
        let workspaceRoot, fsprojPaths, csprojPaths = discoverSolutionProjects fullTarget
        let gitMeta = tryDiscoverGitMetadata workspaceRoot

        // If git root covers workspaceRoot, rebase paths against git.RootPath so Archify `--repo-root` source beacons match 100%!
        let effectiveRoot =
            match gitMeta with
            | Some g when workspaceRoot.StartsWith(g.RootPath, StringComparison.Ordinal) -> g.RootPath
            | _ -> workspaceRoot

        let coreRelPaths, shellRelPaths, assaySummaries = parseAssayBoundaryConfigs effectiveRoot
        let sqlHydraEngines = parseSqlHydraTomlConfigs workspaceRoot

        let fsExtractions =
            if fsprojPaths.IsEmpty then []
            else FSharpAstExtractor.extractProjects effectiveRoot fsprojPaths sqlHydraEngines coreRelPaths shellRelPaths

        let csExtractions =
            if csprojPaths.IsEmpty then []
            else
                let coreHash = HashSet<string>(coreRelPaths, StringComparer.OrdinalIgnoreCase)
                let shellHash = HashSet<string>(shellRelPaths, StringComparer.OrdinalIgnoreCase)
                CSharpExtractor.ExtractProjects(effectiveRoot, csprojPaths, coreHash, shellHash)
                |> Seq.toList

        let firstProjId =
            (fsExtractions |> List.tryHead |> Option.map (fun x -> x.Project.Id))
            |> Option.orElseWith (fun () -> csExtractions |> List.tryHead |> Option.map (fun x -> x.Project.Id))

        let polyProjs, polyEps, sqlAndJsonResources, sqlAccesses =
            scanSqlAndArtifactFiles workspaceRoot firstProjId

        // Rebase scanSqlAndArtifactFiles spans if effectiveRoot != workspaceRoot
        let rebaseSpan (sp: SourceSpan) =
            if effectiveRoot = workspaceRoot then sp
            else
                let fullP = Path.GetFullPath(Path.Combine(workspaceRoot, sp.Path))
                SourceSpan.normalize (Path.GetRelativePath(effectiveRoot, fullP)) sp.StartLine sp.EndLine sp.Label

        let title =
            match explicitTitle with
            | Some t when not (String.IsNullOrWhiteSpace t) -> t.Trim()
            | _ ->
                if File.Exists fullTarget then Path.GetFileNameWithoutExtension(fullTarget)
                else Path.GetFileName(fullTarget.TrimEnd('/', '\\'))

        let allProjects =
            (fsExtractions |> List.map _.Project)
            @ (csExtractions |> List.map _.Project)
            @ (polyProjs |> List.map (fun p ->
                if effectiveRoot = workspaceRoot then p
                else { p with RelativePath = Path.GetRelativePath(effectiveRoot, Path.Combine(workspaceRoot, p.RelativePath)).Replace('\\', '/') }))

        let allEndpoints =
            (fsExtractions |> List.collect _.Endpoints)
            @ (csExtractions |> List.collect (fun c -> c.Endpoints |> Seq.toList))
            @ (polyEps |> List.map (fun e -> { e with Span = rebaseSpan e.Span }))

        let allDomainTypes =
            (fsExtractions |> List.collect _.DomainTypes)
            @ (csExtractions |> List.collect (fun c -> c.DomainTypes |> Seq.toList))

        let allSmartCtors =
            (fsExtractions |> List.collect _.SmartConstructors)
            @ (csExtractions |> List.collect (fun c -> c.SmartConstructors |> Seq.toList))

        let allResources =
            (fsExtractions |> List.collect _.DataResources)
            @ (csExtractions |> List.collect (fun c -> c.DataResources |> Seq.toList))
            @ (sqlAndJsonResources |> List.map (fun r -> { r with Span = rebaseSpan r.Span }))

        let allAccesses =
            (fsExtractions |> List.collect _.DataAccesses)
            @ (csExtractions |> List.collect (fun c -> c.DataAccesses |> Seq.toList))
            @ (sqlAccesses |> List.map (fun a -> { a with Span = rebaseSpan a.Span }))

        let allDi =
            csExtractions |> List.collect (fun c -> c.DiBindings |> Seq.toList)

        let allSymDeps =
            (fsExtractions |> List.collect _.SymbolDependencies)
            @ (csExtractions |> List.collect (fun c -> c.SymbolDependencies |> Seq.toList))

        let allExtCalls =
            (fsExtractions |> List.collect _.ExternalCalls)
            @ (csExtractions |> List.collect (fun c -> c.ExternalCalls |> Seq.toList))

        let allStubs =
            (fsExtractions |> List.collect _.StubsAndWarnings)
            @ (csExtractions |> List.collect (fun c -> c.StubsAndWarnings |> Seq.toList))

        let allSourceFiles =
            (fsExtractions |> List.collect _.SourceFiles)
            @ (csExtractions |> List.collect (fun c -> c.SourceFiles |> Seq.toList))

        let allFileDeps =
            (fsExtractions |> List.collect _.FileDependencies)
            @ (csExtractions |> List.collect (fun c -> c.FileDependencies |> Seq.toList))

        let allFuncMetrics =
            (fsExtractions |> List.collect _.FunctionMetrics)
            @ (csExtractions |> List.collect (fun c -> c.FunctionMetrics |> Seq.toList))

        { Title = title
          TargetPath = fullTarget
          Git = gitMeta
          Projects = allProjects
          Endpoints = allEndpoints
          DomainTypes = allDomainTypes
          SmartConstructors = allSmartCtors
          DataResources = allResources
          DataAccesses = allAccesses
          DiBindings = allDi
          SymbolDependencies = allSymDeps
          ExternalCalls = allExtCalls
          StubsAndWarnings = allStubs
          AssaySummaries = assaySummaries
          SourceFiles = allSourceFiles
          FileDependencies = allFileDeps
          FunctionMetrics = allFuncMetrics }
