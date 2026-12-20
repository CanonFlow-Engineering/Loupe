namespace Loupe.Extract.FSharp

open System
open System.Collections.Generic
open System.IO
open System.Text.Json
open System.Xml.Linq
open FSharp.Compiler.CodeAnalysis
open FSharp.Compiler.Symbols
open FSharp.Compiler.Text
open Loupe.Core

type FSharpProjectExtraction =
    { Project: ProjectFact
      Endpoints: EndpointFact list
      DomainTypes: DomainTypeFact list
      SmartConstructors: (string * string * SourceSpan) list
      DataResources: DataResourceFact list
      DataAccesses: DataAccessFact list
      SymbolDependencies: SymbolDependencyFact list
      ExternalCalls: (string * string * string * SourceSpan) list
      StubsAndWarnings: StubOrWarningFact list
      SourceFiles: SourceFileFact list
      FileDependencies: FileDependencyFact list
      FunctionMetrics: FunctionMetricFact list }

module FSharpAstExtractor =

    let private sharedChecker =
        lazy (FSharpChecker.Create(projectCacheSize = 32, keepAssemblyContents = true))

    let private platformDllPaths =
        lazy
            (let paths = HashSet<string>(StringComparer.OrdinalIgnoreCase)
             match AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") with
             | :? string as tpa ->
                 for p in tpa.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries) do
                     if File.Exists p then paths.Add p |> ignore
             | _ -> ()

             let coreDir = Path.GetDirectoryName(typeof<obj>.Assembly.Location)
             if not (String.IsNullOrEmpty coreDir) then
                 let parent1 = Directory.GetParent(coreDir)
                 let parent2 = if isNull parent1 then null else parent1.Parent
                 if not (isNull parent2) then
                     let aspDir = Path.Combine(parent2.FullName, "Microsoft.AspNetCore.App")
                     if Directory.Exists aspDir then
                         let latest =
                             Directory.GetDirectories(aspDir)
                             |> Array.sortDescending
                             |> Array.tryHead
                         match latest with
                         | Some dir ->
                             for dll in Directory.GetFiles(dir, "*.dll") do
                                 let fn = Path.GetFileName(dll)
                                 if not (paths |> Seq.exists (fun x -> String.Equals(Path.GetFileName(x), fn, StringComparison.OrdinalIgnoreCase))) then
                                     paths.Add dll |> ignore
                         | None -> ()

             paths |> Seq.sort |> Seq.toList)

    let private resolveNuGetDllsFromAssets (fsprojPath: string) : string list =
        let projDir = Path.GetDirectoryName(fsprojPath)
        let assetsPath = Path.Combine(projDir, "obj", "project.assets.json")
        let home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
        let nugetRoot = Path.Combine(home, ".nuget", "packages")
        if not (File.Exists assetsPath) || not (Directory.Exists nugetRoot) then
            []
        else
            try
                use doc = JsonDocument.Parse(File.ReadAllBytes(assetsPath))
                let mutable targetsEl = Unchecked.defaultof<JsonElement>
                if not (doc.RootElement.TryGetProperty("targets", &targetsEl)) then
                    []
                else
                    let found = ResizeArray<string>()
                    let seenNames = HashSet<string>(StringComparer.OrdinalIgnoreCase)
                    let mutable tookFirstTfm = false
                    for tfmProp in targetsEl.EnumerateObject() do
                        if not tookFirstTfm then
                            tookFirstTfm <- true
                            for pkgProp in tfmProp.Value.EnumerateObject() do
                                let parts = pkgProp.Name.Split('/')
                                if parts.Length = 2 then
                                    let pkgDir = Path.Combine(nugetRoot, parts.[0].ToLowerInvariant(), parts.[1])
                                    let mutable compileEl = Unchecked.defaultof<JsonElement>
                                    let hasSection =
                                        pkgProp.Value.TryGetProperty("compile", &compileEl)
                                        || pkgProp.Value.TryGetProperty("runtime", &compileEl)
                                    if hasSection then
                                        for dllProp in compileEl.EnumerateObject() do
                                            if dllProp.Name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) then
                                                let fullDll = Path.Combine(pkgDir, dllProp.Name.Replace('/', Path.DirectorySeparatorChar))
                                                let fn = Path.GetFileName(fullDll)
                                                if File.Exists fullDll && seenNames.Add fn then
                                                    found.Add fullDll
                    found |> Seq.toList
            with _ -> []

    let private tryFindBuiltOutputDll (projPath: string) : string option =
        let projDir = Path.GetDirectoryName(projPath)
        let projName = Path.GetFileNameWithoutExtension(projPath)
        let binDir = Path.Combine(projDir, "bin")
        if not (Directory.Exists binDir) then None
        else
            Directory.GetFiles(binDir, projName + ".dll", SearchOption.AllDirectories)
            |> Array.sortByDescending File.GetLastWriteTimeUtc
            |> Array.tryHead

    type private ParsedFsprojMeta =
        { FullPath: string
          Name: string
          Sdk: string
          OutputType: string
          TargetFrameworks: string list
          CompileFiles: string list
          ProjectReferences: string list
          PackageReferences: string list }

    let private parseFsprojXml (fsprojPath: string) : ParsedFsprojMeta =
        let fullPath = Path.GetFullPath(fsprojPath)
        let projDir = Path.GetDirectoryName(fullPath)
        let name = Path.GetFileNameWithoutExtension(fullPath)
        try
            let xdoc = XDocument.Load(fullPath)
            let sdk =
                match xdoc.Root with
                | null -> "Microsoft.NET.Sdk"
                | r ->
                    match r.Attribute(XName.Get("Sdk")) with
                    | null -> "Microsoft.NET.Sdk"
                    | a -> a.Value
            let mutable outType = "Library"
            let tfms = ResizeArray<string>()
            let compiles = ResizeArray<string>()
            let projRefs = ResizeArray<string>()
            let pkgRefs = ResizeArray<string>()

            for el in xdoc.Descendants() do
                match el.Name.LocalName with
                | "OutputType" -> outType <- el.Value.Trim()
                | "TargetFramework" | "TargetFrameworks" ->
                    for p in el.Value.Split(';', StringSplitOptions.RemoveEmptyEntries ||| StringSplitOptions.TrimEntries) do
                        tfms.Add p
                | "Compile" ->
                    let incAttr = el.Attribute(XName.Get("Include"))
                    if not (isNull incAttr) && not (String.IsNullOrWhiteSpace incAttr.Value) then
                        let rel = incAttr.Value.Replace('\\', Path.DirectorySeparatorChar)
                        if rel.Contains("*") then
                            let dirPart = Path.GetDirectoryName(rel)
                            let patPart = Path.GetFileName(rel)
                            let searchDir = if String.IsNullOrEmpty dirPart then projDir else Path.Combine(projDir, dirPart)
                            if Directory.Exists searchDir then
                                for f in Directory.GetFiles(searchDir, patPart) |> Array.sort do
                                    compiles.Add(Path.GetFullPath(f))
                        else
                            let fullFile = Path.GetFullPath(Path.Combine(projDir, rel))
                            if File.Exists fullFile then compiles.Add fullFile
                | "ProjectReference" ->
                    let incAttr = el.Attribute(XName.Get("Include"))
                    if not (isNull incAttr) && not (String.IsNullOrWhiteSpace incAttr.Value) then
                        let resolved = Path.GetFullPath(Path.Combine(projDir, incAttr.Value.Replace('\\', Path.DirectorySeparatorChar)))
                        projRefs.Add resolved
                | "PackageReference" ->
                    let incAttr = el.Attribute(XName.Get("Include"))
                    if not (isNull incAttr) && not (String.IsNullOrWhiteSpace incAttr.Value) then
                        pkgRefs.Add incAttr.Value
                | _ -> ()

            { FullPath = fullPath
              Name = name
              Sdk = sdk
              OutputType = outType
              TargetFrameworks = if tfms.Count = 0 then [ "net10.0" ] else tfms |> Seq.distinct |> Seq.toList
              CompileFiles = compiles |> Seq.toList
              ProjectReferences = projRefs |> Seq.distinct |> Seq.toList
              PackageReferences = pkgRefs |> Seq.distinct |> Seq.toList }
        with _ ->
            { FullPath = fullPath
              Name = name
              Sdk = "Microsoft.NET.Sdk"
              OutputType = "Library"
              TargetFrameworks = [ "net10.0" ]
              CompileFiles = []
              ProjectReferences = []
              PackageReferences = [] }

    let private sortFsprojsTopologically (metas: ParsedFsprojMeta list) : ParsedFsprojMeta list =
        let byPath = metas |> List.map (fun m -> (m.FullPath.ToLowerInvariant(), m)) |> Map.ofList
        let visited = HashSet<string>(StringComparer.OrdinalIgnoreCase)
        let ordered = ResizeArray<ParsedFsprojMeta>()

        let rec visit (m: ParsedFsprojMeta) =
            if visited.Add m.FullPath then
                for pr in m.ProjectReferences do
                    match Map.tryFind (pr.ToLowerInvariant()) byPath with
                    | Some child -> visit child
                    | None -> ()
                ordered.Add m

        for m in metas |> List.sortBy _.FullPath do
            visit m

        ordered |> Seq.toList

    let private classifyFSharpRole
        (meta: ParsedFsprojMeta)
        (relPath: string)
        (coreRelPaths: Set<string>)
        (shellRelPaths: Set<string>)
        : ArchitecturalRole =
        let low = meta.Name.ToLowerInvariant()
        let pkgs = meta.PackageReferences |> List.map _.ToLowerInvariant()
        if low.EndsWith(".tests") || low.EndsWith(".test") || low.Contains(".adversary")
           || pkgs |> List.exists (fun p -> p.Contains("expecto") || p.Contains("xunit") || p.Contains("fscheck")) then
            VerificationHarness
        elif coreRelPaths.Contains relPath
             || low.EndsWith(".domain")
             || low.EndsWith(".core")
             || low.EndsWith(".rules")
             || low = "hallmark" then
            FunctionalCore
        elif meta.Sdk.EndsWith(".Web", StringComparison.OrdinalIgnoreCase)
             || low.EndsWith(".api")
             || low.EndsWith(".cli")
             || low.EndsWith(".ui")
             || low.EndsWith(".wasm")
             || pkgs |> List.exists (fun p -> p.Contains("avalonia") || p.Contains("fable") || p.Contains("giraffe") || p.Contains("argu")) then
            EntrySurface
        elif low.EndsWith(".worker") || low.EndsWith(".etl") || low.EndsWith(".emit") then
            WorkerOrPipeline
        elif low.EndsWith(".storage.postgres") || low.EndsWith(".adapter") || low.EndsWith(".infrastructure") then
            PersistenceAdapter
        elif shellRelPaths.Contains relPath || meta.OutputType.Equals("Exe", StringComparison.OrdinalIgnoreCase) then
            ApplicationOrchestrator
        else
            ApplicationOrchestrator

    let private makeSpan (workspaceRoot: string) (r: range) (label: string) : SourceSpan =
        let rel =
            try Path.GetRelativePath(workspaceRoot, r.FileName).Replace('\\', '/')
            with _ -> Path.GetFileName(r.FileName)
        SourceSpan.normalize rel r.StartLine r.EndLine label

    let private looksLikeSql (s: string) =
        let u = s.ToUpperInvariant()
        u.Contains("SELECT ")
        || u.Contains("INSERT INTO ")
        || u.Contains("UPDATE ")
        || u.Contains("DELETE FROM ")
        || u.Contains("CREATE TABLE ")
        || u.Contains("PG_ADVISORY_")
        || u.Contains("PG_CREATE_LOGICAL_REPLICATION_SLOT")
        || u.Contains("PG_LOGICAL_SLOT_")
        || u.Contains("READ_PARQUET(")
        || u.Contains("TRANSACTION_READ_ONLY")

    let private tryExtractStringLiteral (expr: FSharpExpr) : string option =
        let rec loop e =
            match e with
            | FSharpExprPatterns.Const(:? string as s, _) -> Some s
            | FSharpExprPatterns.NewUnionCase(_, _, [ singleArg ]) -> loop singleArg
            | FSharpExprPatterns.Coerce(_, inner) -> loop inner
            | FSharpExprPatterns.Let((_, _, _), body) -> loop body
            | _ -> None
        loop expr

    /// Build FSharpProjectOptions directly in-process for fast, SDK-version-independent semantic checking.
    let private buildProjectOptions
        (meta: ParsedFsprojMeta)
        (builtOptionsByPath: Map<string, string * FSharpProjectOptions>)
        : string * FSharpProjectOptions =
        let nugetDlls = resolveNuGetDllsFromAssets meta.FullPath
        let baseDlls = platformDllPaths.Value

        let seenNames = HashSet<string>(StringComparer.OrdinalIgnoreCase)
        let finalDlls = ResizeArray<string>()

        // Keep coherent host runtime + FSharp.Core assemblies first, then layer third-party NuGet DLLs
        for dll in baseDlls @ nugetDlls do
            let fn = Path.GetFileName(dll)
            if fn <> "mscorlib.dll" && seenNames.Add fn then
                finalDlls.Add dll

        // Include sibling built C# or F# output DLLs if not loaded via FSharpReferencedProject
        let fsharpRefs = ResizeArray<FSharpReferencedProject>()
        for pr in meta.ProjectReferences do
            match Map.tryFind (pr.ToLowerInvariant()) builtOptionsByPath with
            | Some(outDll, refOpts) ->
                fsharpRefs.Add(FSharpReferencedProject.FSharpReference(outDll, refOpts))
            | None ->
                match tryFindBuiltOutputDll pr with
                | Some dll when seenNames.Add(Path.GetFileName(dll)) ->
                    finalDlls.Add dll
                | _ -> ()

        let syntheticOut = Path.Combine(Path.GetDirectoryName(meta.FullPath), "obj", meta.Name + ".loupe.dll")
        let otherOpts =
            [| yield "--simpleresolution"
               yield "--noframework"
               yield "--targetprofile:netcore"
               yield "--target:library"
               yield "--nowarn:FS3511"
               yield "-o:" + syntheticOut
               for dll in finalDlls do
                   yield "-r:" + dll |]

        let opts : FSharpProjectOptions =
            { ProjectFileName = meta.FullPath
              ProjectId = None
              SourceFiles = meta.CompileFiles |> List.toArray
              OtherOptions = otherOpts
              ReferencedProjects = fsharpRefs |> Seq.toArray
              IsIncompleteTypeCheckEnvironment = false
              UseScriptResolutionRules = false
              LoadTime = DateTime.UtcNow
              UnresolvedReferences = None
              OriginalLoadReferences = []
              Stamp = None }

        (syntheticOut, opts)

    let private extractHydraRecordColumns (entity: FSharpEntity) : (string * string * ColumnSchema list) option =
        if not entity.IsFSharpRecord then None
        else
            let fields = entity.FSharpFields |> Seq.toList
            let hasProviderAttr =
                fields
                |> List.exists (fun f ->
                    f.PropertyAttributes
                    |> Seq.exists (fun a ->
                        try a.AttributeType.DisplayName.Contains("ProviderDbType") with _ -> false))
            if not hasProviderAttr then None
            else
                let schemaName =
                    match entity.DeclaringEntity with
                    | Some parent -> parent.LogicalName
                    | None -> "public"
                let tableName = entity.LogicalName
                let cols =
                    fields
                    |> List.mapi (fun idx f ->
                        let dbTypeAttr =
                            f.PropertyAttributes
                            |> Seq.tryPick (fun a ->
                                try
                                    if a.AttributeType.DisplayName.Contains("ProviderDbType") && a.ConstructorArguments.Count > 0 then
                                        Some(string (snd a.ConstructorArguments.[0]))
                                    else None
                                with _ -> None)
                        let fTypeStr =
                            try f.FieldType.Format(FSharpDisplayContext.Empty) with _ -> "text"
                        let isNull =
                            fTypeStr.Contains("option") || fTypeStr.Contains("Option") || fTypeStr.Contains("Nullable")
                        let colName = f.Name
                        let lowCol = colName.ToLowerInvariant()
                        let singularTable =
                            if tableName.EndsWith("s") && tableName.Length > 2 then tableName.Substring(0, tableName.Length - 1).ToLowerInvariant()
                            else tableName.ToLowerInvariant()
                        let keyRole =
                            if idx = 0 && (lowCol = "id" || lowCol = singularTable + "_id") then PrimaryKey
                            elif idx > 0 && lowCol.EndsWith("_id") then
                                let prefix = lowCol.Substring(0, lowCol.Length - 3)
                                ForeignKey(prefix + "s." + lowCol)
                            else OrdinaryColumn
                        { Name = colName
                          DataType = (dbTypeAttr |> Option.defaultValue fTypeStr).ToLowerInvariant()
                          IsNullable = isNull
                          KeyRole = keyRole
                          CheckConstraint = None })
                Some(schemaName, tableName, cols)

    let private extractNoSqlDocumentColumns (docEntity: FSharpEntity) : (ColumnSchema list * bool) =
        if not docEntity.IsFSharpRecord then ([], false)
        else
            let mutable hasNested = false
            let cols =
                docEntity.FSharpFields
                |> Seq.map (fun f ->
                    let jsonName =
                        f.PropertyAttributes
                        |> Seq.tryPick (fun a ->
                            try
                                if a.AttributeType.DisplayName.Contains("JsonPropertyName") && a.ConstructorArguments.Count > 0 then
                                    Some(string (snd a.ConstructorArguments.[0]))
                                else None
                            with _ -> None)
                        |> Option.defaultValue f.Name
                    let isReq =
                        f.PropertyAttributes
                        |> Seq.exists (fun a ->
                            try a.AttributeType.DisplayName.Contains("Required") with _ -> false)
                    let tStr =
                        try f.FieldType.Format(FSharpDisplayContext.Empty) with _ -> "string"
                    if tStr.Contains("Document_") || tStr.Contains(" list") then
                        hasNested <- true
                    let keyRole =
                        if jsonName = "event_id" || jsonName = "doc_id" || jsonName.EndsWith("_id") && isReq then
                            PrimaryKey
                        else OrdinaryColumn
                    { Name = jsonName
                      DataType = tStr
                      IsNullable = not isReq && tStr.Contains("option")
                      KeyRole = keyRole
                      CheckConstraint = None })
                |> Seq.toList
            (cols, hasNested)

    let extractProjects
        (workspaceRoot: string)
        (fsprojPaths: string list)
        (sqlHydraEnginesByNamespace: Map<string, StoreKind>)
        (coreRelPaths: Set<string>)
        (shellRelPaths: Set<string>)
        : FSharpProjectExtraction list =

        let fullRoot = Path.GetFullPath(workspaceRoot)
        let metas =
            fsprojPaths
            |> List.map parseFsprojXml
            |> sortFsprojsTopologically

        let checker = sharedChecker.Value
        let mutable builtOptions = Map.empty<string, string * FSharpProjectOptions>

        // Cross-project dictionary of NoSqlHydra resource bindings (`Generated.CdcEnvelope.topic` -> resourceId)
        let hydraBindingToResource = Dictionary<string, string * StoreKind>(StringComparer.Ordinal)
        // Cross-project dictionary of NoSqlHydra Document type FullName -> resourceIds
        let hydraDocTypeToResources = Dictionary<string, ResizeArray<string * StoreKind>>(StringComparer.Ordinal)
        // Cross-project dictionary of SqlHydra table record FullName -> (resourceId, StoreKind, schema, table)
        let sqlHydraRecordToResource = Dictionary<string, string * StoreKind * string * string>(StringComparer.Ordinal)
        // Cross-project dictionary of F# Entity FullName -> relative workspace file path
        let entityToRelFile = Dictionary<string, string>(StringComparer.Ordinal)

        metas
        |> List.map (fun meta ->
            let relProjPath = Path.GetRelativePath(fullRoot, meta.FullPath).Replace('\\', '/')
            let projId = Grouping.sanitizeId "proj" meta.Name
            let role = classifyFSharpRole meta relProjPath coreRelPaths shellRelPaths
            let boundaryOrigin =
                if coreRelPaths.Contains relProjPath then ".fsassayrc (Core)"
                elif shellRelPaths.Contains relProjPath then ".fsassayrc (Shell)"
                else "heuristic"

            let totalLoc =
                meta.CompileFiles
                |> List.sumBy (fun f ->
                    try File.ReadLines(f) |> Seq.length with _ -> 0)

            let outDll, projOpts = buildProjectOptions meta builtOptions
            builtOptions <- Map.add (meta.FullPath.ToLowerInvariant()) (outDll, projOpts) builtOptions

            let endpoints = ResizeArray<EndpointFact>()
            let domainTypes = ResizeArray<DomainTypeFact>()
            let smartCtors = ResizeArray<string * string * SourceSpan>()
            let resources = ResizeArray<DataResourceFact>()
            let accesses = ResizeArray<DataAccessFact>()
            let symDeps = ResizeArray<SymbolDependencyFact>()
            let extCalls = ResizeArray<string * string * string * SourceSpan>()
            let stubs = ResizeArray<StubOrWarningFact>()
            let sourceFiles = ResizeArray<SourceFileFact>()
            let fileDeps = ResizeArray<FileDependencyFact>()
            let funcMetrics = ResizeArray<FunctionMetricFact>()

            let isTestProj = role = VerificationHarness
            for cf in meta.CompileFiles do
                try
                    let text = File.ReadAllText(cf)
                    let loc = text.Split('\n').Length
                    let relCf = Path.GetRelativePath(fullRoot, cf).Replace('\\', '/')
                    let isGen =
                        Path.GetFileName(cf).StartsWith("Generated", StringComparison.OrdinalIgnoreCase)
                        || text.StartsWith("// Generated", StringComparison.Ordinal)
                        || text.StartsWith("// This code was generated", StringComparison.Ordinal)
                    let fRole =
                        if isTestProj then "test"
                        elif isGen then "generated"
                        else "source"
                    if text.Length <= 512_000 then
                        sourceFiles.Add
                            { Path = relCf
                              ProjectId = projId
                              SourceText = text
                              LinesOfCode = loc
                              Role = fRole }
                with _ -> ()

            // Detect Avalonia / Fable channel entrypoints at project level if present
            if meta.PackageReferences |> List.exists (fun p -> p.Contains("Avalonia", StringComparison.OrdinalIgnoreCase)) then
                let sp =
                    meta.CompileFiles |> List.tryLast
                    |> Option.map (fun f -> SourceSpan.normalize (Path.GetRelativePath(fullRoot, f)) 1 1 meta.Name)
                    |> Option.defaultValue (SourceSpan.normalize relProjPath 1 1 meta.Name)
                endpoints.Add
                    { Id = Grouping.sanitizeId "ui" (meta.Name + "_avalonia")
                      ProjectId = projId
                      OwnerSymbol = meta.Name
                      Kind = DesktopView("Avalonia", meta.Name)
                      Summary = "Avalonia cross-platform desktop UI"
                      HandlerDependencies = []
                      Span = sp }

            if meta.PackageReferences |> List.exists (fun p -> p.Contains("Fable", StringComparison.OrdinalIgnoreCase)) then
                let sp =
                    meta.CompileFiles |> List.tryLast
                    |> Option.map (fun f -> SourceSpan.normalize (Path.GetRelativePath(fullRoot, f)) 1 1 meta.Name)
                    |> Option.defaultValue (SourceSpan.normalize relProjPath 1 1 meta.Name)
                endpoints.Add
                    { Id = Grouping.sanitizeId "wasm" (meta.Name + "_fable")
                      ProjectId = projId
                      OwnerSymbol = meta.Name
                      Kind = WebSurface("Fable/JS", meta.Name)
                      Summary = "Fable F#-to-TypeScript/Browser runtime bridge"
                      HandlerDependencies = []
                      Span = sp }

            let checkResultOpt =
                if meta.CompileFiles.IsEmpty then None
                else
                    try
                        Some(checker.ParseAndCheckProject(projOpts) |> Async.RunSynchronously)
                    with _ -> None

            match checkResultOpt with
            | None -> ()
            | Some checkResults ->
                let implFiles =
                    try checkResults.AssemblyContents.ImplementationFiles
                    with _ -> []
                let unionMetaByFullName = Dictionary<string, FSharpEntity * UnionCaseFact list * SourceSpan>(StringComparer.Ordinal)
                let transitionsByUnion = Dictionary<string, ResizeArray<StateTransitionFact>>(StringComparer.Ordinal)
                let smartCtorsByType = Dictionary<string, ResizeArray<string>>(StringComparer.Ordinal)
                let depCounter = Dictionary<string * string, int * SourceSpan>()

                let addTransition (uFullName: string) (tr: StateTransitionFact) =
                    match transitionsByUnion.TryGetValue(uFullName) with
                    | true, list -> list.Add tr
                    | false, _ ->
                        let list = ResizeArray<StateTransitionFact>()
                        list.Add tr
                        transitionsByUnion.[uFullName] <- list

                // Pass 1 over all declarations: collect Entities (DUs, Argu CLIs, SqlHydra tables, NoSqlHydra bindings)
                let rec collectEntities (decl: FSharpImplementationFileDeclaration) =
                    match decl with
                    | FSharpImplementationFileDeclaration.Entity(entity, subDecls) ->
                        let entityFullName =
                            try entity.FullName with _ -> entity.LogicalName
                        let span = makeSpan fullRoot entity.DeclarationLocation entity.DisplayName
                        if not (String.IsNullOrEmpty entityFullName) && not (String.IsNullOrEmpty span.Path) && not (span.Path.StartsWith("..", StringComparison.Ordinal)) then
                            entityToRelFile.[entityFullName] <- span.Path

                        // 1a. Check SqlHydra Table Record
                        match extractHydraRecordColumns entity with
                        | Some(schemaName, tableName, cols) ->
                            let nsPrefix =
                                if entityFullName.Contains(".") then
                                    entityFullName.Substring(0, entityFullName.IndexOf('.'))
                                else ""
                            let storeKind =
                                sqlHydraEnginesByNamespace
                                |> Map.tryPick (fun ns sk ->
                                    if entityFullName.StartsWith(ns, StringComparison.OrdinalIgnoreCase)
                                       || ns.StartsWith(nsPrefix, StringComparison.OrdinalIgnoreCase) && not (String.IsNullOrEmpty nsPrefix) then
                                        Some sk
                                    else None)
                                |> Option.defaultValue Postgres
                            let resId = Grouping.sanitizeId "tbl" (schemaName + "_" + tableName)
                            let isOutbox = tableName.Contains("outbox", StringComparison.OrdinalIgnoreCase)
                            resources.Add
                                { Id = resId
                                  Store = storeKind
                                  DisplayName = schemaName + "." + tableName
                                  DomainTag = schemaName
                                  Detail = RelationalTable(schemaName, tableName, cols, isOutbox)
                                  Grade = Exact
                                  Span = span }
                            sqlHydraRecordToResource.[entityFullName] <- (resId, storeKind, schemaName, tableName)
                        | None -> ()

                        // 1b. Check F# Discriminated Union (Argu CLI vs Domain State/Outcome Union)
                        let isUnion = try entity.IsFSharpUnion with _ -> false
                        if isUnion then
                            let implementsArgu =
                                try
                                    entity.AllInterfaces
                                    |> Seq.exists (fun iface ->
                                        iface.TypeDefinition.LogicalName.Contains("IArgParserTemplate"))
                                with _ -> false

                            if implementsArgu then
                                for uc in entity.UnionCases do
                                    let flagName = "--" + uc.Name.ToLowerInvariant().Replace('_', '-')
                                    endpoints.Add
                                        { Id = Grouping.sanitizeId "cli" (meta.Name + "_" + uc.Name)
                                          ProjectId = projId
                                          OwnerSymbol = entityFullName
                                          Kind = CliCommand flagName
                                          Summary = "Argu CLI argument " + flagName
                                          HandlerDependencies = []
                                          Span = makeSpan fullRoot uc.DeclarationLocation uc.Name }
                            else
                                let stdSkip =
                                    entity.LogicalName = "FSharpOption`1"
                                    || entity.LogicalName = "FSharpResult`2"
                                    || entity.LogicalName = "FSharpChoice`2"
                                    || entity.LogicalName = "FSharpList`1"
                                if not stdSkip && entity.UnionCases.Count >= 2 then
                                    let cases =
                                        entity.UnionCases
                                        |> Seq.map (fun uc ->
                                            let flds =
                                                uc.Fields
                                                |> Seq.map (fun f ->
                                                    let ft =
                                                        try f.FieldType.TypeDefinition.DisplayName
                                                        with _ -> "value"
                                                    (f.Name, ft))
                                                |> Seq.toList
                                            { Name = uc.Name; Fields = flds })
                                        |> Seq.toList
                                    unionMetaByFullName.[entityFullName] <- (entity, cases, span)

                        for sub in subDecls do
                            collectEntities sub

                    | FSharpImplementationFileDeclaration.MemberOrFunctionOrValue(v, args, body) ->
                        // Check NoSqlHydra generated value bindings:
                        // `let topic: Topic<Document> = NoSqlHydra.Topic "tradepulse.cdc.events"`
                        // `let keys: Keyspace<Document> = NoSqlHydra.Keyspace "tradepulse:credit"`
                        // `let index: Index<Document> = NoSqlHydra.Index "tradepulse-dossiers"`
                        if args.IsEmpty then
                            try
                                let retType = v.FullType
                                if retType.HasTypeDefinition then
                                    let tdName = retType.TypeDefinition.FullName
                                    let vFull = v.FullName
                                    let span = makeSpan fullRoot v.DeclarationLocation v.DisplayName
                                    let docEntityOpt =
                                        if retType.GenericArguments.Count >= 1 && retType.GenericArguments.[0].HasTypeDefinition then
                                            Some retType.GenericArguments.[0].TypeDefinition
                                        else None
                                    let docCols, hasNested =
                                        match docEntityOpt with
                                        | Some de -> extractNoSqlDocumentColumns de
                                        | None -> ([], false)

                                    let registerDocMap (resId: string) (sk: StoreKind) =
                                        hydraBindingToResource.[vFull] <- (resId, sk)
                                        match docEntityOpt with
                                        | Some de ->
                                            let dfn = de.FullName
                                            match hydraDocTypeToResources.TryGetValue(dfn) with
                                            | true, lst -> lst.Add(resId, sk)
                                            | false, _ ->
                                                let lst = ResizeArray<string * StoreKind>()
                                                lst.Add(resId, sk)
                                                hydraDocTypeToResources.[dfn] <- lst
                                        | None -> ()

                                    if tdName = "NoSqlHydra.Topic`1" then
                                        let topicName = tryExtractStringLiteral body |> Option.defaultValue v.LogicalName
                                        let resId = Grouping.sanitizeId "kafka" topicName
                                        resources.Add
                                            { Id = resId
                                              Store = Kafka
                                              DisplayName = topicName
                                              DomainTag = "kafka"
                                              Detail = KafkaTopic(topicName, docCols)
                                              Grade = Exact
                                              Span = span }
                                        registerDocMap resId Kafka
                                    elif tdName = "NoSqlHydra.Keyspace`1" then
                                        let prefix = tryExtractStringLiteral body |> Option.defaultValue v.LogicalName
                                        let resId = Grouping.sanitizeId "valkey" prefix
                                        resources.Add
                                            { Id = resId
                                              Store = Valkey
                                              DisplayName = prefix
                                              DomainTag = "valkey"
                                              Detail = ValkeyKeyspace(prefix, "JSON Keyspace", None)
                                              Grade = Exact
                                              Span = span }
                                        registerDocMap resId Valkey
                                    elif tdName = "NoSqlHydra.Index`1" then
                                        let idxName = tryExtractStringLiteral body |> Option.defaultValue v.LogicalName
                                        let resId = Grouping.sanitizeId "os" idxName
                                        resources.Add
                                            { Id = resId
                                              Store = OpenSearch
                                              DisplayName = idxName
                                              DomainTag = "opensearch"
                                              Detail = OpenSearchIndex(idxName, hasNested, None, None, docCols)
                                              Grade = Exact
                                              Span = span }
                                        registerDocMap resId OpenSearch
                            with _ -> ()
                    | FSharpImplementationFileDeclaration.InitAction _ -> ()

                for file in implFiles do
                    let decls = try file.Declarations with _ -> []
                    for decl in decls do
                        try collectEntities decl with _ -> ()

                // Pass 2: Walk every function/member body for calls, SqlHydra CEs, NoSqlHydra calls, SQL strings, DU transitions, smart ctors, endpoints, and stubs!
                let recordSqlString (callerMod: string) (storeKind: StoreKind) (sql: string) (span: SourceSpan) =
                    let parsed = SqlParser.parseSqlText "public" sql
                    for (s, t, cols, isOutbox) in parsed.CreatedTables do
                        let resId = Grouping.sanitizeId "tbl" (s + "_" + t)
                        resources.Add
                            { Id = resId
                              Store = storeKind
                              DisplayName = if s = "public" then t else s + "." + t
                              DomainTag = s
                              Detail = RelationalTable(s, t, cols, isOutbox)
                              Grade = Declared
                              Span = span }
                    for (s, t, op, txNote) in parsed.TableOps do
                        if op <> AcquireAdvisoryLock && op <> ReadOnlyPreflight then
                            let resId = Grouping.sanitizeId "tbl" (s + "_" + t)
                            resources.Add
                                { Id = resId
                                  Store = storeKind
                                  DisplayName = if s = "public" then t else s + "." + t
                                  DomainTag = s
                                  Detail = RelationalTable(s, t, [], t.Contains("outbox", StringComparison.OrdinalIgnoreCase))
                                  Grade = Inferred
                                  Span = span }
                            accesses.Add
                                { CallerProjectId = projId
                                  CallerSymbol = callerMod
                                  ResourceId = resId
                                  Operation = op
                                  PayloadType = None
                                  Grade = Inferred
                                  TransactionalNote = txNote
                                  Span = span }
                    for (slotName, plugin) in parsed.ReplicationSlots do
                        let resId = Grouping.sanitizeId "wal" slotName
                        resources.Add
                            { Id = resId
                              Store = Postgres
                              DisplayName = "WAL slot: " + slotName
                              DomainTag = "cdc"
                              Detail = ReplicationSlot(slotName, plugin)
                              Grade = Exact
                              Span = span }
                        accesses.Add
                            { CallerProjectId = projId
                              CallerSymbol = callerMod
                              ResourceId = resId
                              Operation = DrainWalSlot
                              PayloadType = Some plugin
                              Grade = Exact
                              TransactionalNote = Some "logical replication CDC"
                              Span = span }
                    for (pq, pqOp) in parsed.ParquetDatasets do
                        let resId = Grouping.sanitizeId "duck" pq
                        resources.Add
                            { Id = resId
                              Store = DuckDb
                              DisplayName = pq
                              DomainTag = "duckdb"
                              Detail = DuckDbDataset(pq, "Parquet", [])
                              Grade = Declared
                              Span = span }
                        accesses.Add
                            { CallerProjectId = projId
                              CallerSymbol = callerMod
                              ResourceId = resId
                              Operation = pqOp
                              PayloadType = Some "Parquet columnar"
                              Grade = Declared
                              TransactionalNote = None
                              Span = span }

                let inspectExpression
                    (callerMod: string)
                    (fnName: string)
                    (testedCases: ResizeArray<string * string>)
                    (createdCases: ResizeArray<string * string * SourceSpan>)
                    (rootExpr: FSharpExpr) =

                    let recordCrossFileDep (fromPath: string) (line: int) (locOpt: range option) (declEntityName: string) (specifier: string) =
                        try
                            let mutable resolvedTarget : string option = None
                            match locOpt with
                            | Some targetLoc when not (String.IsNullOrEmpty targetLoc.FileName) && File.Exists targetLoc.FileName ->
                                let rel = Path.GetRelativePath(fullRoot, targetLoc.FileName).Replace('\\', '/')
                                if not (rel.StartsWith("..", StringComparison.Ordinal)) then
                                    resolvedTarget <- Some rel
                            | _ -> ()

                            if resolvedTarget.IsNone && not (String.IsNullOrEmpty declEntityName) then
                                match entityToRelFile.TryGetValue(declEntityName) with
                                | true, rel -> resolvedTarget <- Some rel
                                | false, _ ->
                                    let lastDot = declEntityName.LastIndexOf('.')
                                    if lastDot > 0 then
                                        let parentName = declEntityName.Substring(0, lastDot)
                                        match entityToRelFile.TryGetValue(parentName) with
                                        | true, rel -> resolvedTarget <- Some rel
                                        | false, _ -> ()

                            match resolvedTarget with
                            | Some targetRel when targetRel <> fromPath && not (String.IsNullOrEmpty fromPath) ->
                                fileDeps.Add
                                    { FromFile = fromPath
                                      ToFile = targetRel
                                      Specifier = specifier
                                      Line = max 1 line }
                            | _ -> ()
                        with _ -> ()

                    let rec visit (e: FSharpExpr) =
                        match e with
                        | FSharpExprPatterns.UnionCaseTest(inner, unionType, uc) ->
                            visit inner
                            try
                                if unionType.HasTypeDefinition then
                                    let ufn = unionType.TypeDefinition.FullName
                                    if unionMetaByFullName.ContainsKey ufn then
                                        testedCases.Add(ufn, uc.Name)
                            with _ -> ()

                        | FSharpExprPatterns.NewUnionCase(unionType, uc, argExprs) ->
                            for a in argExprs do visit a
                            try
                                if unionType.HasTypeDefinition then
                                    let ufn = unionType.TypeDefinition.FullName
                                    let sp = makeSpan fullRoot e.Range fnName
                                    recordCrossFileDep sp.Path sp.StartLine (Some unionType.TypeDefinition.DeclarationLocation) ufn (unionType.TypeDefinition.DisplayName + "." + uc.Name)
                                    if unionMetaByFullName.ContainsKey ufn then
                                        createdCases.Add(ufn, uc.Name, sp)
                            with _ -> ()

                        | FSharpExprPatterns.Const(:? string as lit, _) ->
                            let sp = makeSpan fullRoot e.Range fnName
                            if looksLikeSql lit then
                                recordSqlString callerMod Postgres lit sp
                            elif lit.StartsWith("--") && lit.Length >= 4 && lit.Length <= 32 && not (lit.Contains(" ")) && (callerMod.EndsWith("Program") || callerMod.Contains("Cli")) then
                                endpoints.Add
                                    { Id = Grouping.sanitizeId "cli" (meta.Name + "_" + lit)
                                      ProjectId = projId
                                      OwnerSymbol = callerMod
                                      Kind = CliCommand lit
                                      Summary = "CLI flag " + lit
                                      HandlerDependencies = []
                                      Span = sp }
                            elif (lit.StartsWith("hallmark_") || lit.StartsWith("sonde_") || lit.StartsWith("dart_")) && not (lit.Contains(" ")) && not (lit.EndsWith("_")) then
                                endpoints.Add
                                    { Id = Grouping.sanitizeId "mcp" lit
                                      ProjectId = projId
                                      OwnerSymbol = callerMod
                                      Kind = McpTool lit
                                      Summary = "MCP JSON-RPC stdio tool " + lit
                                      HandlerDependencies = []
                                      Span = sp }
                            elif lit.Contains("/_aliases") then
                                let resId = Grouping.sanitizeId "os" "opensearch_alias_cutover"
                                resources.Add
                                    { Id = resId
                                      Store = OpenSearch
                                      DisplayName = "OpenSearch _aliases"
                                      DomainTag = "opensearch"
                                      Detail = OpenSearchIndex("_aliases", false, None, Some "v1->v2 atomic cutover", [])
                                      Grade = Declared
                                      Span = sp }
                                accesses.Add
                                    { CallerProjectId = projId
                                      CallerSymbol = callerMod
                                      ResourceId = resId
                                      Operation = AliasCutover
                                      PayloadType = None
                                      Grade = Declared
                                      TransactionalNote = Some "atomic index alias swap"
                                      Span = sp }
                            elif lit.Contains("?routing=") && lit.Contains("/_doc/") then
                                let idxPart = lit.Split('/').[0].Replace("%s", "join-index")
                                let resId = Grouping.sanitizeId "os" idxPart
                                resources.Add
                                    { Id = resId
                                      Store = OpenSearch
                                      DisplayName = idxPart
                                      DomainTag = "opensearch"
                                      Detail = OpenSearchIndex(idxPart, false, Some "parent-child ?routing=", None, [])
                                      Grade = Declared
                                      Span = sp }
                                accesses.Add
                                    { CallerProjectId = projId
                                      CallerSymbol = callerMod
                                      ResourceId = resId
                                      Operation = IndexWrite
                                      PayloadType = Some "parent-child routed document"
                                      Grade = Declared
                                      TransactionalNote = Some "explicit shard co-location ?routing="
                                      Span = sp }

                        | FSharpExprPatterns.NewObject(ctor, typeArgs, argExprs) ->
                            for a in argExprs do visit a
                            let sp = makeSpan fullRoot e.Range fnName
                            let ctorType =
                                try ctor.DeclaringEntity |> Option.map _.FullName |> Option.defaultValue ""
                                with _ -> ""
                            if ctorType.Contains("NotImplementedException") then
                                stubs.Add
                                    { ProjectId = projId
                                      Symbol = callerMod + "." + fnName
                                      Kind = "STUB"
                                      Detail = "Raises NotImplementedException"
                                      Span = sp }
                            elif ctorType.Contains("NpgsqlCommand") || ctorType.Contains("SqliteCommand") then
                                let store = if ctorType.Contains("Sqlite") then Sqlite else Postgres
                                match argExprs |> List.tryPick tryExtractStringLiteral with
                                | Some sql -> recordSqlString callerMod store sql sp
                                | None -> ()
                            else
                                let _ = typeArgs
                                ()

                        | FSharpExprPatterns.Call(objOpt, func, _, typeArgs, argExprs) ->
                            objOpt |> Option.iter visit
                            for a in argExprs do visit a

                            let sp = makeSpan fullRoot e.Range fnName
                            let declEntity =
                                try func.DeclaringEntity |> Option.map _.FullName |> Option.defaultValue ""
                                with _ -> ""
                            let methodLogical = func.LogicalName

                            // Record cross-file / cross-project dependency when callee is declared in another workspace file
                            let spec =
                                if String.IsNullOrEmpty declEntity then methodLogical
                                else (declEntity.Split('.') |> Array.last) + "." + methodLogical
                            recordCrossFileDep sp.Path sp.StartLine (try Some func.DeclarationLocation with _ -> None) declEntity spec

                            // Record module-to-module dependency
                            if not (String.IsNullOrEmpty declEntity)
                               && not (declEntity.StartsWith("System.", StringComparison.Ordinal))
                               && not (declEntity.StartsWith("Microsoft.", StringComparison.Ordinal))
                               && declEntity <> callerMod then
                                let key = (callerMod, declEntity)
                                match depCounter.TryGetValue(key) with
                                | true, (cnt, prevSp) -> depCounter.[key] <- (cnt + 1, prevSp)
                                | false, _ -> depCounter.[key] <- (1, sp)

                            // 1. SqlHydra.Query Builders (`Select*Builder`, `Insert*Builder`, `Update*Builder`, `Delete*Builder`)
                            if declEntity.StartsWith("SqlHydra.Query.", StringComparison.Ordinal) then
                                let opOpt =
                                    if declEntity.Contains("Insert") then
                                        if methodLogical.Contains("OnConflict") then Some TableUpsert else Some TableInsert
                                    elif declEntity.Contains("Update") then Some TableUpdate
                                    elif declEntity.Contains("Delete") then Some TableDelete
                                    elif declEntity.Contains("Select") then Some TableSelect
                                    else None

                                match opOpt with
                                | Some op ->
                                    for ta in typeArgs do
                                        try
                                            if ta.HasTypeDefinition then
                                                let tfn = ta.TypeDefinition.FullName
                                                match sqlHydraRecordToResource.TryGetValue(tfn) with
                                                | true, (resId, _, _, tblName) ->
                                                    accesses.Add
                                                        { CallerProjectId = projId
                                                          CallerSymbol = callerMod
                                                          ResourceId = resId
                                                          Operation = op
                                                          PayloadType = Some tblName
                                                          Grade = Exact
                                                          TransactionalNote = Some "SqlHydra.Query typed CE"
                                                          Span = sp }
                                                | false, _ -> ()
                                        with _ -> ()
                                | None -> ()

                            // 2. NoSqlHydra Adapters (`Kafka`, `Redis`, `OpenSearch`, `Builders.search`)
                            elif declEntity.StartsWith("NoSqlHydra.", StringComparison.Ordinal) then
                                let resolveHydraTarget (preferredStore: StoreKind) : string option =
                                    let byArgValue =
                                        argExprs
                                        |> List.tryPick (fun a ->
                                            match a with
                                            | FSharpExprPatterns.Value v ->
                                                match hydraBindingToResource.TryGetValue(v.FullName) with
                                                | true, (rid, _) -> Some rid
                                                | false, _ -> None
                                            | _ -> None)
                                    match byArgValue with
                                    | Some rid -> Some rid
                                    | None ->
                                        typeArgs
                                        |> List.tryPick (fun ta ->
                                            try
                                                if ta.HasTypeDefinition then
                                                    match hydraDocTypeToResources.TryGetValue(ta.TypeDefinition.FullName) with
                                                    | true, lst ->
                                                        lst |> Seq.tryFind (fun (_, sk) -> sk = preferredStore)
                                                        |> Option.orElse (Seq.tryHead lst)
                                                        |> Option.map fst
                                                    | false, _ -> None
                                                else None
                                            with _ -> None)

                                if declEntity.Contains("Adapters.Kafka") then
                                    let opOpt =
                                        match methodLogical with
                                        | "publish" | "tombstone" -> Some PublishTopic
                                        | "consume" | "consumeWith" -> Some ConsumeTopic
                                        | _ -> None
                                    match opOpt, resolveHydraTarget Kafka with
                                    | Some op, Some rid ->
                                        accesses.Add
                                            { CallerProjectId = projId
                                              CallerSymbol = callerMod
                                              ResourceId = rid
                                              Operation = op
                                              PayloadType = Some "NoSqlHydra.Topic<'Doc>"
                                              Grade = Exact
                                              TransactionalNote = Some("Kafka." + methodLogical)
                                              Span = sp }
                                    | _ -> ()

                                elif declEntity.Contains("Adapters.Redis") then
                                    let opOpt =
                                        match methodLogical with
                                        | "get" | "hashGet" -> Some CacheRead
                                        | "set" | "delete" | "hashSet" | "hashRemove" | "pipeline" | "transaction" -> Some CacheWrite
                                        | "range" -> Some StreamRead
                                        | "append" | "appendBounded" | "deleteEntry" -> Some StreamAppend
                                        | _ -> None
                                    match opOpt, resolveHydraTarget Valkey with
                                    | Some op, Some rid ->
                                        accesses.Add
                                            { CallerProjectId = projId
                                              CallerSymbol = callerMod
                                              ResourceId = rid
                                              Operation = op
                                              PayloadType = Some "NoSqlHydra.Keyspace<'Doc>"
                                              Grade = Exact
                                              TransactionalNote = Some("Redis." + methodLogical)
                                              Span = sp }
                                    | _ -> ()

                                elif declEntity.Contains("Adapters.OpenSearch") || (declEntity.Contains("Builders") && methodLogical = "search") then
                                    let opOpt =
                                        match methodLogical with
                                        | "bulkIndex" -> Some IndexBulkWrite
                                        | "put" | "replace" | "delete" -> Some IndexWrite
                                        | "search" | "searchPage" | "get" | "getVersioned" | "terms" | "stats" -> Some IndexQuery
                                        | _ -> None
                                    match opOpt, resolveHydraTarget OpenSearch with
                                    | Some op, Some rid ->
                                        accesses.Add
                                            { CallerProjectId = projId
                                              CallerSymbol = callerMod
                                              ResourceId = rid
                                              Operation = op
                                              PayloadType = Some "NoSqlHydra.Index<'Doc>"
                                              Grade = Exact
                                              TransactionalNote = Some("OpenSearch." + methodLogical)
                                              Span = sp }
                                    | _ -> ()

                            // 3. Giraffe & Minimal API HTTP Routes
                            elif (methodLogical = "route" || methodLogical = "routef" || methodLogical = "routeCi")
                                 && declEntity.Contains("Giraffe", StringComparison.OrdinalIgnoreCase) then
                                let routeStr = argExprs |> List.tryPick tryExtractStringLiteral |> Option.defaultValue "/"
                                endpoints.Add
                                    { Id = Grouping.sanitizeId "http" (meta.Name + "_giraffe_" + routeStr)
                                      ProjectId = projId
                                      OwnerSymbol = callerMod
                                      Kind = HttpRoute("HTTP", routeStr, None)
                                      Summary = "Giraffe route " + routeStr
                                      HandlerDependencies = []
                                      Span = sp }
                            elif methodLogical = "MapGet" || methodLogical = "MapPost" || methodLogical = "MapPut" || methodLogical = "MapDelete" then
                                let verb = methodLogical.Substring(3).ToUpperInvariant()
                                let routeStr = argExprs |> List.tryPick tryExtractStringLiteral |> Option.defaultValue "/"
                                endpoints.Add
                                    { Id = Grouping.sanitizeId "http" (meta.Name + "_" + verb + "_" + routeStr)
                                      ProjectId = projId
                                      OwnerSymbol = callerMod
                                      Kind = HttpRoute(verb, routeStr, None)
                                      Summary = verb + " " + routeStr
                                      HandlerDependencies = []
                                      Span = sp }

                            // 4. External HTTP Client calls
                            elif declEntity.Contains("System.Net.Http.HttpClient")
                                 && (methodLogical = "PostAsync" || methodLogical = "PutAsync" || methodLogical = "GetAsync" || methodLogical = "SendAsync") then
                                let targetUrl = argExprs |> List.tryPick tryExtractStringLiteral |> Option.defaultValue "http-endpoint"
                                if targetUrl.Contains("tradepulse-") || targetUrl.Contains("_bulk") || targetUrl.Contains("_search") then
                                    let idxName = targetUrl.Split('/').[0]
                                    if not (String.IsNullOrWhiteSpace idxName) && not (idxName.StartsWith("_")) then
                                        let resId = Grouping.sanitizeId "os" idxName
                                        resources.Add
                                            { Id = resId
                                              Store = OpenSearch
                                              DisplayName = idxName
                                              DomainTag = "opensearch"
                                              Detail = OpenSearchIndex(idxName, false, None, None, [])
                                              Grade = Inferred
                                              Span = sp }
                                        let op = if methodLogical = "GetAsync" || targetUrl.Contains("_search") then IndexQuery else IndexWrite
                                        accesses.Add
                                            { CallerProjectId = projId
                                              CallerSymbol = callerMod
                                              ResourceId = resId
                                              Operation = op
                                              PayloadType = None
                                              Grade = Inferred
                                              TransactionalNote = None
                                              Span = sp }
                                else
                                    extCalls.Add(projId, callerMod + "." + fnName, methodLogical + " " + targetUrl, sp)

                        | FSharpExprPatterns.Value v ->
                            let sp = makeSpan fullRoot e.Range fnName
                            try
                                let vEntity =
                                    try v.DeclaringEntity |> Option.map _.FullName |> Option.defaultValue ""
                                    with _ -> ""
                                if not (String.IsNullOrEmpty vEntity)
                                   && not (vEntity.StartsWith("System.", StringComparison.Ordinal))
                                   && not (vEntity.StartsWith("Microsoft.", StringComparison.Ordinal)) then
                                    let spec = (vEntity.Split('.') |> Array.last) + "." + v.LogicalName
                                    recordCrossFileDep sp.Path sp.StartLine (try Some v.DeclarationLocation with _ -> None) vEntity spec
                                    if vEntity <> callerMod then
                                        let key = (callerMod, vEntity)
                                        match depCounter.TryGetValue(key) with
                                        | true, (cnt, prevSp) -> depCounter.[key] <- (cnt + 1, prevSp)
                                        | false, _ -> depCounter.[key] <- (1, sp)
                            with _ -> ()
                            // Direct value reference to SqlHydra table (`tradepulse.buyers`)
                            try
                                if v.FullType.HasTypeDefinition && v.FullType.TypeDefinition.FullName.StartsWith("SqlHydra.Query.QuerySource") then
                                    if v.FullType.GenericArguments.Count >= 1 && v.FullType.GenericArguments.[0].HasTypeDefinition then
                                        let tfn = v.FullType.GenericArguments.[0].TypeDefinition.FullName
                                        match sqlHydraRecordToResource.TryGetValue(tfn) with
                                        | true, (resId, _, _, tblName) ->
                                            accesses.Add
                                                { CallerProjectId = projId
                                                  CallerSymbol = callerMod
                                                  ResourceId = resId
                                                  Operation = TableSelect
                                                  PayloadType = Some tblName
                                                  Grade = Exact
                                                  TransactionalNote = Some "SqlHydra table reference"
                                                  Span = sp }
                                        | false, _ -> ()
                            with _ -> ()

                        | FSharpExprPatterns.Let((_, valExpr, _), body) ->
                            visit valExpr
                            visit body
                        | FSharpExprPatterns.LetRec(bindings, body) ->
                            for (_, be, _) in bindings do visit be
                            visit body
                        | FSharpExprPatterns.Application(fnExpr, _, args) ->
                            visit fnExpr
                            for a in args do visit a
                        | FSharpExprPatterns.TypeLambda(_, body) ->
                            visit body
                        | FSharpExprPatterns.IfThenElse(c, t, f) ->
                            visit c; visit t; visit f
                        | FSharpExprPatterns.DecisionTree(c, targets) ->
                            visit c
                            for (_, te) in targets do visit te
                        | FSharpExprPatterns.DecisionTreeSuccess(_, args) ->
                            for a in args do visit a
                        | FSharpExprPatterns.Sequential(e1, e2) ->
                            visit e1; visit e2
                        | FSharpExprPatterns.Lambda(_, body) ->
                            visit body
                        | FSharpExprPatterns.NewRecord(recType, args) ->
                            for a in args do visit a
                            try
                                if recType.HasTypeDefinition then
                                    let sp = makeSpan fullRoot e.Range fnName
                                    recordCrossFileDep sp.Path sp.StartLine (Some recType.TypeDefinition.DeclarationLocation) recType.TypeDefinition.FullName recType.TypeDefinition.DisplayName
                            with _ -> ()
                        | FSharpExprPatterns.NewAnonRecord(_, args)
                        | FSharpExprPatterns.NewTuple(_, args)
                        | FSharpExprPatterns.NewArray(_, args)
                        | FSharpExprPatterns.TraitCall(_, _, _, _, _, args) ->
                            for a in args do visit a
                        | FSharpExprPatterns.AnonRecordGet(inner, _, _)
                        | FSharpExprPatterns.TupleGet(_, _, inner)
                        | FSharpExprPatterns.Coerce(_, inner)
                        | FSharpExprPatterns.AddressOf inner
                        | FSharpExprPatterns.TypeTest(_, inner)
                        | FSharpExprPatterns.UnionCaseGet(inner, _, _, _)
                        | FSharpExprPatterns.UnionCaseTag(inner, _)
                        | FSharpExprPatterns.Quote inner ->
                            visit inner
                        | FSharpExprPatterns.FSharpFieldGet(innerOpt, recType, fld) ->
                            innerOpt |> Option.iter visit
                            try
                                if recType.HasTypeDefinition then
                                    let sp = makeSpan fullRoot e.Range fnName
                                    recordCrossFileDep sp.Path sp.StartLine (Some recType.TypeDefinition.DeclarationLocation) recType.TypeDefinition.FullName (recType.TypeDefinition.DisplayName + "." + fld.Name)
                            with _ -> ()
                        | FSharpExprPatterns.FSharpFieldSet(objOpt, _, _, valExpr) ->
                            objOpt |> Option.iter visit
                            visit valExpr
                        | FSharpExprPatterns.TryFinally(e1, e2, _, _) ->
                            visit e1; visit e2
                        | FSharpExprPatterns.TryWith(e1, _, e2, _, e3, _, _) ->
                            visit e1; visit e2; visit e3
                        | FSharpExprPatterns.WhileLoop(c, b, _) ->
                            visit c; visit b
                        | FSharpExprPatterns.FastIntegerForLoop(s, f, b, _, _, _) ->
                            visit s; visit f; visit b
                        | FSharpExprPatterns.ObjectExpr(_, baseCall, overrides, ifaceImpls) ->
                            visit baseCall
                            for ov in overrides do visit ov.Body
                            for (_, impls) in ifaceImpls do
                                for im in impls do visit im.Body
                        | _ -> ()

                    try visit rootExpr with _ -> ()

                let measureFSharpFunction (sp: SourceSpan) (fnName: string) (qualName: string) (expr: FSharpExpr) : FunctionMetricFact =
                    let mutable complexity = 1
                    let mutable maxNesting = 0
                    let mutable deepestLine = sp.StartLine

                    let rec measure (depth: int) (e: FSharpExpr) =
                        let bumpDepth (r: range) =
                            let nd = depth + 1
                            if nd > maxNesting then
                                maxNesting <- nd
                                deepestLine <- r.StartLine
                            nd

                        match e with
                        | FSharpExprPatterns.IfThenElse(c, t, f) ->
                            complexity <- complexity + 1
                            let nd = bumpDepth e.Range
                            measure depth c
                            measure nd t
                            measure nd f
                        | FSharpExprPatterns.DecisionTree(c, targets) ->
                            if targets.Length > 1 then
                                complexity <- complexity + (targets.Length - 1)
                            let nd = if targets.Length > 1 then bumpDepth e.Range else depth
                            measure depth c
                            for (_, te) in targets do measure nd te
                        | FSharpExprPatterns.TryWith(e1, _, e2, _, e3, _, _) ->
                            complexity <- complexity + 1
                            let nd = bumpDepth e.Range
                            measure nd e1; measure nd e2; measure nd e3
                        | FSharpExprPatterns.WhileLoop(c, b, _) ->
                            complexity <- complexity + 1
                            let nd = bumpDepth e.Range
                            measure depth c; measure nd b
                        | FSharpExprPatterns.FastIntegerForLoop(s, f, b, _, _, _) ->
                            complexity <- complexity + 1
                            let nd = bumpDepth e.Range
                            measure depth s; measure depth f; measure nd b
                        | FSharpExprPatterns.Let((_, ve, _), body) ->
                            measure depth ve; measure depth body
                        | FSharpExprPatterns.LetRec(bs, body) ->
                            for (_, be, _) in bs do measure depth be
                            measure depth body
                        | FSharpExprPatterns.Sequential(e1, e2) ->
                            measure depth e1; measure depth e2
                        | FSharpExprPatterns.Lambda(_, body) ->
                            measure depth body
                        | FSharpExprPatterns.Application(fnE, _, args) ->
                            measure depth fnE
                            for a in args do measure depth a
                        | FSharpExprPatterns.Call(objOpt, _, _, _, args) ->
                            objOpt |> Option.iter (measure depth)
                            for a in args do measure depth a
                        | FSharpExprPatterns.TryFinally(e1, e2, _, _) ->
                            measure depth e1; measure depth e2
                        | _ -> ()

                    try measure 0 expr with _ -> ()
                    let sLine = max 1 sp.StartLine
                    let eLine = max sLine (max sp.EndLine expr.Range.EndLine)
                    { File = sp.Path
                      Name = fnName
                      QualName = qualName
                      StartLine = sLine
                      EndLine = eLine
                      Complexity = complexity
                      Nesting = maxNesting
                      DeepestLine = min eLine (max sLine deepestLine) }

                let rec walkDeclarations (enclosingMod: string) (decl: FSharpImplementationFileDeclaration) =
                    match decl with
                    | FSharpImplementationFileDeclaration.Entity(entity, subDecls) ->
                        let modName = try entity.FullName with _ -> entity.LogicalName
                        for sub in subDecls do
                            try walkDeclarations modName sub with _ -> ()
                    | FSharpImplementationFileDeclaration.MemberOrFunctionOrValue(v, args, body) ->
                        let fnName = v.LogicalName
                        let sp = makeSpan fullRoot v.DeclarationLocation v.DisplayName
                        if not args.IsEmpty && not (fnName.StartsWith("get_")) && not (fnName.StartsWith("set_")) then
                            funcMetrics.Add(measureFSharpFunction sp fnName (enclosingMod + "." + fnName) body)

                        // Check smart constructor (`create`, `tryCreate`, `parse`, `token`) returning Result/Option in FunctionalCore
                        if not args.IsEmpty
                           && (fnName = "create" || fnName = "tryCreate" || fnName = "parse" || fnName = "compile") then
                            try
                                let retStr = v.ReturnParameter.Type.Format(FSharpDisplayContext.Empty)
                                if retStr.Contains("Result") || retStr.Contains("Option") || retStr.Contains("option") || fnName = "compile" then
                                    smartCtors.Add(projId, enclosingMod + "." + fnName, sp)
                                    match smartCtorsByType.TryGetValue(enclosingMod) with
                                    | true, lst -> lst.Add(enclosingMod + "." + fnName)
                                    | false, _ ->
                                        let lst = ResizeArray<string>()
                                        lst.Add(enclosingMod + "." + fnName)
                                        smartCtorsByType.[enclosingMod] <- lst
                            with _ -> ()

                        // Detect DuckDB CLI runner modules (`DuckDbEtl.runBatch`, `DuckDbRecon.*`)
                        if enclosingMod.Contains("DuckDb", StringComparison.OrdinalIgnoreCase) && fnName.StartsWith("run", StringComparison.OrdinalIgnoreCase) then
                            let resId = Grouping.sanitizeId "duck" "duckdb_batch_etl"
                            resources.Add
                                { Id = resId
                                  Store = DuckDb
                                  DisplayName = "DuckDB Batch ETL"
                                  DomainTag = "duckdb"
                                  Detail = DuckDbDataset("DuckDB :memory: / Parquet ETL", "SQL+Parquet", [])
                                  Grade = Exact
                                  Span = sp }
                            accesses.Add
                                { CallerProjectId = projId
                                  CallerSymbol = enclosingMod
                                  ResourceId = resId
                                  Operation = BatchAnalyticsSql
                                  PayloadType = Some "DuckDB batch SQL"
                                  Grade = Exact
                                  TransactionalNote = Some "isolated DuckDB batch engine"
                                  Span = sp }

                        let tested = ResizeArray<string * string>()
                        let created = ResizeArray<string * string * SourceSpan>()
                        inspectExpression enclosingMod fnName tested created body

                        // Pair tested DU cases with constructed DU cases in the same function to emit exact state transitions!
                        // Skip functions that construct >= 4 distinct cases of the same DU simultaneously (category/ledger builders, not state transitions).
                        let distinctCreatedByUnion =
                            created
                            |> Seq.groupBy (fun (u, _, _) -> u)
                            |> Seq.map (fun (u, items) -> (u, items |> Seq.map (fun (_, c, _) -> c) |> Seq.distinct |> Seq.length))
                            |> Map.ofSeq

                        for (uFull, fromCase) in tested |> Seq.distinct do
                            let createdCount = Map.tryFind uFull distinctCreatedByUnion |> Option.defaultValue 0
                            if createdCount <= 3 then
                                for (uFull2, toCase, trSpan) in created do
                                    if uFull = uFull2 && fromCase <> toCase then
                                        let isErr =
                                            toCase.Contains("Fail", StringComparison.OrdinalIgnoreCase)
                                            || toCase.Contains("Reject", StringComparison.OrdinalIgnoreCase)
                                            || toCase.Contains("Denied", StringComparison.OrdinalIgnoreCase)
                                            || toCase.Contains("Conflict", StringComparison.OrdinalIgnoreCase)
                                        addTransition
                                            uFull
                                            { FromState = fromCase
                                              ToState = toCase
                                              Trigger = fnName
                                              IsErrorOrGuard = isErr
                                              Grade = Exact
                                              Span = trSpan }
                    | FSharpImplementationFileDeclaration.InitAction expr ->
                        let tested = ResizeArray<string * string>()
                        let created = ResizeArray<string * string * SourceSpan>()
                        inspectExpression enclosingMod "init" tested created expr

                for file in implFiles do
                    let decls = try file.Declarations with _ -> []
                    for decl in decls do
                        try walkDeclarations meta.Name decl with _ -> ()

                // Materialize F# DomainTypeFacts
                for kv in unionMetaByFullName do
                    let uFull = kv.Key
                    let (entity, cases, span) = kv.Value
                    let trs =
                        match transitionsByUnion.TryGetValue(uFull) with
                        | true, lst -> lst |> Seq.distinctBy (fun t -> (t.FromState, t.ToState, t.Trigger)) |> Seq.toList
                        | false, _ -> []
                    let sCtors =
                        smartCtors
                        |> Seq.map (fun (_, fn, _) -> fn)
                        |> Seq.truncate 3
                        |> Seq.toList
                    domainTypes.Add
                        { Id = Grouping.sanitizeId "du" entity.LogicalName
                          ProjectId = projId
                          FullName = uFull
                          ShortName = entity.DisplayName
                          Kind = FSharpDiscriminatedUnion
                          Cases = cases
                          Transitions = trs
                          SmartConstructors = sCtors
                          Span = span }

                for kv in depCounter do
                    let (fromMod, toMod) = kv.Key
                    let (cnt, sp) = kv.Value
                    symDeps.Add
                        { FromProjectId = projId
                          FromModuleOrType = fromMod
                          ToModuleOrType = toMod
                          CallCount = cnt
                          Span = sp }

            let projFact =
                { Id = projId
                  Name = meta.Name
                  RelativePath = relProjPath
                  Language = FSharp
                  Role = role
                  TargetFrameworks = meta.TargetFrameworks
                  ProjectReferences =
                    meta.ProjectReferences
                    |> List.map (fun p -> Path.GetRelativePath(fullRoot, p).Replace('\\', '/'))
                  PackageReferences = meta.PackageReferences
                  FileCount = meta.CompileFiles.Length
                  LinesOfCode = totalLoc
                  BoundaryOrigin = boundaryOrigin }

            { Project = projFact
              Endpoints = endpoints |> Seq.toList
              DomainTypes = domainTypes |> Seq.toList
              SmartConstructors = smartCtors |> Seq.toList
              DataResources = resources |> Seq.toList
              DataAccesses = accesses |> Seq.toList
              SymbolDependencies = symDeps |> Seq.toList
              ExternalCalls = extCalls |> Seq.toList
              StubsAndWarnings = stubs |> Seq.toList
              SourceFiles = sourceFiles |> Seq.toList
              FileDependencies = fileDeps |> Seq.toList
              FunctionMetrics = funcMetrics |> Seq.toList })
