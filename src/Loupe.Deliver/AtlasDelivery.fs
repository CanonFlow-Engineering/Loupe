namespace Loupe.Deliver

open System
open System.Diagnostics
open System.IO
open Loupe.Core
open Loupe.Core.ArchifyEmitter

type DeliveredArtifact =
    { Kind: string
      HtmlPath: string
      SpecPath: string
      QualityUsed: string
      Succeeded: bool
      Diagnostic: string option }

type AtlasDeliveryReport =
    { Title: string
      OutputDirectory: string
      ProjectCount: int
      EndpointCount: int
      DomainUnionCount: int
      DataResourceCount: int
      DataAccessCount: int
      CrossStoreLinkCount: int
      Artifacts: DeliveredArtifact list
      SondeSkeletonPath: string
      SummaryJsonPath: string }

module AtlasDelivery =

    let resolveDefaultArchifyCli () : string =
        let envVal = Environment.GetEnvironmentVariable("LOUPE_ARCHIFY_CLI")
        if not (String.IsNullOrWhiteSpace envVal) && File.Exists envVal then
            Path.GetFullPath(envVal)
        else
            let candidates =
                [ Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "archify", "archify", "bin", "archify.mjs"))
                  "/home/arun/Developer/CanonFlow-Engineering/archify/archify/bin/archify.mjs" ]
            candidates
            |> List.tryFind File.Exists
            |> Option.defaultValue "/home/arun/Developer/CanonFlow-Engineering/archify/archify/bin/archify.mjs"

    let resolveWorkbenchScript () : string =
        let candidates =
            [ Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "eng", "build-workbench.mjs"))
              "/home/arun/Developer/CanonFlow-Engineering/Loupe/eng/build-workbench.mjs" ]
        candidates
        |> List.tryFind File.Exists
        |> Option.defaultValue "/home/arun/Developer/CanonFlow-Engineering/Loupe/eng/build-workbench.mjs"

    let private runNodeArchify (workDir: string) (archifyCli: string) (args: string list) : int * string * string =
        let psi =
            ProcessStartInfo(
                FileName = "node",
                WorkingDirectory = workDir,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false
            )
        psi.ArgumentList.Add archifyCli
        for a in args do
            psi.ArgumentList.Add a

        use proc = Process.Start(psi)
        if isNull proc then
            (1, "", "Failed to start node process")
        else
            let stdout = proc.StandardOutput.ReadToEnd()
            let stderr = proc.StandardError.ReadToEnd()
            proc.WaitForExit(60_000) |> ignore
            (proc.ExitCode, stdout, stderr)

    let checkArchifyDoctor (archifyCli: string) : Result<string, string> =
        if not (File.Exists archifyCli) then
            Error("Archify CLI not found at: " + archifyCli)
        else
            let code, stdout, stderr = runNodeArchify (Path.GetDirectoryName(archifyCli)) archifyCli [ "doctor" ]
            if code = 0 then Ok(stdout.Trim())
            else Error((stderr + "\n" + stdout).Trim())

    let private stripConnectionLabelsFromArchJson (jsonText: string) : string =
        System.Text.RegularExpressions.Regex.Replace(
            jsonText,
            @",\s*""label"":\s*""[^""]*""(?=\s*\})",
            ""
        )

    let private deliverNativeDiagram
        (outDir: string)
        (archifyCli: string)
        (gitOpt: GitRepoMetadata option)
        (diagramType: string)
        (specFileName: string)
        (htmlFileName: string)
        (initialQuality: string)
        (specJson: string)
        : DeliveredArtifact =
        let specPath = Path.Combine(outDir, specFileName)
        let htmlPath = Path.Combine(outDir, htmlFileName)
        File.WriteAllText(specPath, specJson)

        let repoArgsFor (useRepoRoot: bool) =
            match useRepoRoot, gitOpt with
            | true, Some g when Directory.Exists g.RootPath -> [ "--repo-root"; g.RootPath ]
            | _ -> []

        let tryValidate (quality: string) (useRepoRoot: bool) (jsonText: string) =
            File.WriteAllText(specPath, jsonText)
            runNodeArchify outDir archifyCli ([ "validate"; diagramType; specFileName; "--quality"; quality ] @ repoArgsFor useRepoRoot)

        let tryFinalize (quality: string) (useRepoRoot: bool) (tag: string) (jsonText: string) =
            File.WriteAllText(specPath, jsonText)
            let reviewDir = Path.Combine(outDir, ".reviews", Path.GetFileNameWithoutExtension(htmlFileName) + "-" + tag)
            Directory.CreateDirectory(reviewDir) |> ignore
            let args =
                [ "finalize"
                  diagramType
                  specFileName
                  htmlFileName
                  "--quality"
                  quality
                  "--out-dir"
                  reviewDir
                  "--json" ]
                @ repoArgsFor useRepoRoot
            runNodeArchify outDir archifyCli args

        // Fast preflight validate (<1s) before launching full finalize!
        let candidates =
            [ yield (initialQuality, true, "q1-git", specJson)
              yield ("standard", true, "std-git", specJson.Replace("\"quality_profile\": \"showcase\"", "\"quality_profile\": \"standard\""))
              if diagramType = "architecture" then
                  let stripped =
                      stripConnectionLabelsFromArchJson (
                          specJson.Replace("\"quality_profile\": \"showcase\"", "\"quality_profile\": \"standard\"")
                      )
                  yield ("standard", true, "std-unlabeled-git", stripped)
                  yield ("standard", false, "std-unlabeled-local", stripped) ]

        let mutable lastErr = ""
        let mutable chosen : (string * bool * string * string) option = None
        for (q, useRepo, tag, candidateJson) in candidates do
            if chosen.IsNone then
                let vc, vo, ve = tryValidate q useRepo candidateJson
                if vc = 0 then
                    chosen <- Some(q, useRepo, tag, candidateJson)
                else
                    lastErr <- (ve + " " + vo).Trim()

        match chosen with
        | Some(q, useRepo, tag, validJson) ->
            let fc, fo, fe = tryFinalize q useRepo tag validJson
            if fc = 0 && File.Exists htmlPath then
                { Kind = diagramType
                  HtmlPath = htmlPath
                  SpecPath = specPath
                  QualityUsed = q
                  Succeeded = true
                  Diagnostic = None }
            else
                let dc, doOut, deErr =
                    runNodeArchify outDir archifyCli ([ "deliver"; diagramType; specFileName; htmlFileName; "--quality"; q; "--json" ] @ repoArgsFor useRepo)
                let msg = (fe + " " + fo + " " + deErr + " " + doOut).Trim()
                { Kind = diagramType
                  HtmlPath = htmlPath
                  SpecPath = specPath
                  QualityUsed = q
                  Succeeded = (dc = 0 && File.Exists htmlPath)
                  Diagnostic = if dc = 0 then None else Some(if msg.Length > 400 then msg.Substring(0, 400) else msg) }
        | None ->
            { Kind = diagramType
              HtmlPath = htmlPath
              SpecPath = specPath
              QualityUsed = initialQuality
              Succeeded = false
              Diagnostic = Some(if lastErr.Length > 400 then lastErr.Substring(0, 400) else lastErr) }

    let private emitSummaryReceiptJson (graph: StitchedSystemGraph) (plan: LoupeAtlasPlan) (artifacts: DeliveredArtifact list) : string =
        let doc =
            ArchifyEmitter.JObj
                [ "schema", JStr "loupe-atlas-receipt/1.0.0"
                  "title", JStr graph.Raw.Title
                  "targetPath", JStr graph.Raw.TargetPath
                  "counts",
                  JObj
                      [ "projects", JInt graph.Raw.Projects.Length
                        "endpoints", JInt graph.Raw.Endpoints.Length
                        "domainUnions", JInt graph.Raw.DomainTypes.Length
                        "smartConstructors", JInt graph.Raw.SmartConstructors.Length
                        "dataResources", JInt graph.MergedResources.Length
                        "dataAccesses", JInt graph.NormalizedAccesses.Length
                        "crossStoreLinks", JInt graph.CrossStoreLinks.Length
                        "diBindings", JInt graph.Raw.DiBindings.Length
                        "projectCycles", JInt graph.ProjectCycles.Length
                        "boundaryViolations", JInt graph.BoundaryViolations.Length
                        "stubsAndWarnings", JInt graph.Raw.StubsAndWarnings.Length ]
                  "projects",
                  JArr(
                      graph.Raw.Projects
                      |> List.map (fun p ->
                          JObj
                              [ "id", JStr p.Id
                                "name", JStr p.Name
                                "language", JStr(SourceLanguage.label p.Language)
                                "role", JStr(ArchitecturalRole.label p.Role)
                                "loc", JInt p.LinesOfCode
                                "files", JInt p.FileCount
                                "boundaryOrigin", JStr p.BoundaryOrigin ])
                  )
                  "dataResources",
                  JArr(
                      graph.MergedResources
                      |> List.map (fun r ->
                          JObj
                              [ "id", JStr r.Id
                                "store", JStr(StoreKind.label r.Store)
                                "name", JStr r.DisplayName
                                "grade", JStr(EpistemicGrade.label r.Grade)
                                "source", JStr(sprintf "%s:%d" r.Span.Path r.Span.StartLine) ])
                  )
                  "crossStoreLinks",
                  JArr(
                      graph.CrossStoreLinks
                      |> List.map (fun l ->
                          JObj
                              [ "from", JStr l.FromResourceId
                                "to", JStr l.ToResourceId
                                "mechanism", JStr l.Mechanism
                                "fidelity", JStr(CrossStoreFidelity.badge l.Fidelity)
                                "grade", JStr(EpistemicGrade.label l.Grade) ])
                  )
                  "domainLifecycles",
                  JArr(
                      plan.Lifecycles
                      |> List.map (fun lc ->
                          JObj
                              [ "type", JStr lc.DomainTypeName
                                "states", JInt lc.States.Length
                                "transitions", JInt lc.Transitions.Length
                                "artifact", JStr lc.FileName ])
                  )
                  "artifacts",
                  JArr(
                      artifacts
                      |> List.map (fun a ->
                          JObj
                              [ "kind", JStr a.Kind
                                "html", JStr(Path.GetFileName(a.HtmlPath))
                                "spec", JStr(Path.GetFileName(a.SpecPath))
                                "quality", JStr a.QualityUsed
                                "succeeded", JBool a.Succeeded ])
                  ) ]
        ArchifyEmitter.toJsonText doc

    let deliverAtlas
        (outDirectory: string)
        (archifyCli: string)
        (graph: StitchedSystemGraph)
        (plan: LoupeAtlasPlan)
        : AtlasDeliveryReport =

        let fullOut = Path.GetFullPath(outDirectory)
        Directory.CreateDirectory(fullOut) |> ignore

        let delivered = ResizeArray<DeliveredArtifact>()

        // 1. L0 Bird's-Eye Architecture (`overview.html`)
        let overviewSpecName = "overview.architecture.json"
        let overviewJson = ArchifyEmitter.emitOverviewArchitectureJson graph.Raw.Git plan.Overview
        // Strip repository block when local git URL isn't a github/gitlab/gitee web URL if needed by deliverNativeDiagram fallback;
        // also prepare clean local-free copy if Attempt 1 fails due to non-GitHub Forgejo URL
        let overviewArt =
            let firstTry = deliverNativeDiagram fullOut archifyCli graph.Raw.Git "architecture" overviewSpecName plan.Overview.FileName "showcase" overviewJson
            if firstTry.Succeeded then firstTry
            else
                let noRepoJson = ArchifyEmitter.emitOverviewArchitectureJson None plan.Overview
                deliverNativeDiagram fullOut archifyCli None "architecture" overviewSpecName plan.Overview.FileName "showcase" noRepoJson
        delivered.Add overviewArt

        // 2. L1 End-to-End Business & Data Flow (`flow-end-to-end.html`)
        let dfSpecName = "flow-end-to-end.dataflow.json"
        let dfJson = ArchifyEmitter.emitDataflowJson graph.Raw.Git plan.Overview.FileName plan.Dataflow
        let dfArt =
            let firstTry = deliverNativeDiagram fullOut archifyCli graph.Raw.Git "dataflow" dfSpecName plan.Dataflow.FileName "showcase" dfJson
            if firstTry.Succeeded then firstTry
            else
                let noRepoJson = ArchifyEmitter.emitDataflowJson None plan.Overview.FileName plan.Dataflow
                deliverNativeDiagram fullOut archifyCli None "dataflow" dfSpecName plan.Dataflow.FileName "showcase" noRepoJson
        delivered.Add dfArt

        // 2b. L1 Per-Entrypoint Call-Slice Sequence Diagrams (`sequence-*.html`)
        for seqPlan in plan.Sequences do
            let seqSpecName = Path.GetFileNameWithoutExtension(seqPlan.FileName) + ".sequence.json"
            let seqJson = ArchifyEmitter.emitSequenceJson graph.Raw.Git (Some plan.Overview.FileName) seqPlan
            let seqArt =
                let firstTry = deliverNativeDiagram fullOut archifyCli graph.Raw.Git "sequence" seqSpecName seqPlan.FileName "showcase" seqJson
                if firstTry.Succeeded then firstTry
                else
                    let noRepoJson = ArchifyEmitter.emitSequenceJson None (Some plan.Overview.FileName) seqPlan
                    deliverNativeDiagram fullOut archifyCli None "sequence" seqSpecName seqPlan.FileName "standard" noRepoJson
            delivered.Add seqArt

        // 3. L2 Domain State Lifecycles (`state-*.html`)
        for lc in plan.Lifecycles do
            let lcSpecName = Path.GetFileNameWithoutExtension(lc.FileName) + ".lifecycle.json"
            let lcJson = ArchifyEmitter.emitLifecycleJson graph.Raw.Git plan.Overview.FileName lc
            let lcArt =
                let firstTry = deliverNativeDiagram fullOut archifyCli graph.Raw.Git "lifecycle" lcSpecName lc.FileName "showcase" lcJson
                if firstTry.Succeeded then firstTry
                else
                    let noRepoJson = ArchifyEmitter.emitLifecycleJson None plan.Overview.FileName lc
                    deliverNativeDiagram fullOut archifyCli None "lifecycle" lcSpecName lc.FileName "showcase" noRepoJson
            delivered.Add lcArt

        // 4. L2 Polyglot Storage Schema ERD (`schema-storage.html`)
        match plan.Erd with
        | Some erd ->
            let erdSpecName = "schema-storage.erd.json"
            let erdJson = ArchifyEmitter.emitErdJson plan.Overview.FileName erd
            let erdArt = deliverNativeDiagram fullOut archifyCli None "erd" erdSpecName erd.FileName erd.QualityProfile erdJson
            delivered.Add erdArt
        | None -> ()

        // 5. L4 Executive Explainer Page (`explainer.html`) embedding the native overview & dataflow specs!
        // Make sure the spec files on disk have clean no-remote-mismatch JSON so `@diagram ... source=` validates cleanly inside Explainer!
        let cleanOverviewSpec = "explainer-overview.architecture.json"
        let cleanDfSpec = "explainer-flow.dataflow.json"
        let baseOverviewNoRepo = ArchifyEmitter.emitOverviewArchitectureJson None plan.Overview
        let _, vOvOut, _ = runNodeArchify fullOut archifyCli [ "validate"; "architecture"; overviewSpecName; "--quality"; "standard" ]
        let _ = vOvOut
        let explainerOverviewJson =
            let tmpPath = Path.Combine(fullOut, cleanOverviewSpec)
            File.WriteAllText(tmpPath, baseOverviewNoRepo)
            let vc, _, _ = runNodeArchify fullOut archifyCli [ "validate"; "architecture"; cleanOverviewSpec; "--quality"; "standard" ]
            if vc = 0 then baseOverviewNoRepo
            else stripConnectionLabelsFromArchJson (baseOverviewNoRepo.Replace("\"quality_profile\": \"showcase\"", "\"quality_profile\": \"standard\""))
        File.WriteAllText(Path.Combine(fullOut, cleanOverviewSpec), explainerOverviewJson)
        File.WriteAllText(
            Path.Combine(fullOut, cleanDfSpec),
            (ArchifyEmitter.emitDataflowJson None plan.Overview.FileName plan.Dataflow)
                .Replace("\"quality_profile\": \"showcase\"", "\"quality_profile\": \"standard\"")
        )

        let explainerMdName = "candidate.archify.md"
        let explainerHtmlName = "explainer.html"
        let explainerMdPath = Path.Combine(fullOut, explainerMdName)
        let explainerHtmlPath = Path.Combine(fullOut, explainerHtmlName)
        let explainerMd = ArchifyEmitter.emitExplainerMarkdown cleanOverviewSpec cleanDfSpec plan
        File.WriteAllText(explainerMdPath, explainerMd)

        let expCode, expOut, expErr =
            runNodeArchify fullOut archifyCli [ "finalize"; "explainer"; explainerMdName; explainerHtmlName; "--quality"; "standard"; "--writing"; "warn"; "--json" ]
        delivered.Add
            { Kind = "explainer"
              HtmlPath = explainerHtmlPath
              SpecPath = explainerMdPath
              QualityUsed = "explainer"
              Succeeded = (expCode = 0 && File.Exists explainerHtmlPath)
              Diagnostic =
                if expCode = 0 then None
                else
                    let m = (expErr + " " + expOut).Trim()
                    Some(if m.Length > 400 then m.Substring(0, 400) else m) }

        // 5b. L3 Source-Backed Code-Analysis Workbench & 2D/3D Module Atlas (`workbench.html`)
        let workbenchScript = resolveWorkbenchScript ()
        if overviewArt.Succeeded && not graph.Raw.SourceFiles.IsEmpty && File.Exists workbenchScript then
            let archifySkillRoot = Path.GetDirectoryName(Path.GetDirectoryName(archifyCli))
            let sourceRoot =
                match graph.Raw.Git with
                | Some g when Directory.Exists g.RootPath -> g.RootPath
                | _ ->
                    if Directory.Exists graph.Raw.TargetPath then graph.Raw.TargetPath
                    else Path.GetDirectoryName(graph.Raw.TargetPath)
            let codeFactsSpecPath = Path.Combine(fullOut, "loupe-code-facts.json")
            let workbenchHtmlPath = Path.Combine(fullOut, "workbench.html")
            File.WriteAllText(codeFactsSpecPath, ArchifyEmitter.emitWorkbenchInputJson sourceRoot graph plan)

            let psi =
                ProcessStartInfo(
                    FileName = "node",
                    WorkingDirectory = fullOut,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false
                )
            for arg in [ workbenchScript; archifySkillRoot; codeFactsSpecPath; overviewArt.SpecPath; overviewArt.HtmlPath; workbenchHtmlPath ] do
                psi.ArgumentList.Add arg
            use proc = Process.Start(psi)
            let wbCode, wbOut, wbErr =
                if isNull proc then (1, "", "Failed starting node workbench bridge")
                else
                    let o = proc.StandardOutput.ReadToEnd()
                    let e = proc.StandardError.ReadToEnd()
                    proc.WaitForExit(30_000) |> ignore
                    (proc.ExitCode, o, e)
            delivered.Add
                { Kind = "workbench"
                  HtmlPath = workbenchHtmlPath
                  SpecPath = codeFactsSpecPath
                  QualityUsed = "3d-atlas"
                  Succeeded = (wbCode = 0 && File.Exists workbenchHtmlPath)
                  Diagnostic =
                    if wbCode = 0 then None
                    else
                        let m = (wbErr + " " + wbOut).Trim()
                        Some(if m.Length > 400 then m.Substring(0, 400) else m) }

        // 6. Sonde Read-Only Reconciliation Probe Skeleton (`sonde-probe.md`)
        let sondePath = Path.Combine(fullOut, "sonde-probe.md")
        File.WriteAllText(sondePath, ArchifyEmitter.emitSondeProbeSkeleton graph)

        // 7. Canonical Loupe Atlas Summary Receipt (`loupe-atlas.json`)
        let artifactsList = delivered |> Seq.toList
        let summaryPath = Path.Combine(fullOut, "loupe-atlas.json")
        File.WriteAllText(summaryPath, emitSummaryReceiptJson graph plan artifactsList)

        { Title = graph.Raw.Title
          OutputDirectory = fullOut
          ProjectCount = graph.Raw.Projects.Length
          EndpointCount = graph.Raw.Endpoints.Length
          DomainUnionCount = graph.Raw.DomainTypes.Length
          DataResourceCount = graph.MergedResources.Length
          DataAccessCount = graph.NormalizedAccesses.Length
          CrossStoreLinkCount = graph.CrossStoreLinks.Length
          Artifacts = artifactsList
          SondeSkeletonPath = sondePath
          SummaryJsonPath = summaryPath }

    /// Compare two target directories or snapshots and emit an Archify Architecture Delta HTML!
    let deliverArchitectureDiff
        (baseOverviewJson: string)
        (headOverviewJson: string)
        (outputHtmlPath: string)
        (archifyCli: string)
        : Result<string, string> =
        let fullHtml = Path.GetFullPath(outputHtmlPath)
        let outDir = Path.GetDirectoryName(fullHtml)
        Directory.CreateDirectory(outDir) |> ignore
        let baseSpec = Path.Combine(outDir, "base.architecture.json")
        let headSpec = Path.Combine(outDir, "head.architecture.json")
        File.WriteAllText(baseSpec, baseOverviewJson)
        File.WriteAllText(headSpec, headOverviewJson)
        let code, stdout, stderr =
            runNodeArchify outDir archifyCli [ "compare"; "architecture"; baseSpec; headSpec; fullHtml; "--quality"; "standard"; "--json" ]
        if code = 0 && File.Exists fullHtml then
            Ok fullHtml
        else
            Error((stderr + "\n" + stdout).Trim())

    /// Deliver a single standalone Per-Entrypoint Sequence slice HTML (`loupe flow`).
    let deliverSingleSequenceFlow
        (targetTitle: string)
        (seqPlan: SequenceDiagramPlan)
        (outputHtmlPath: string)
        (archifyCli: string)
        : Result<string, string> =
        let fullHtml = Path.GetFullPath(outputHtmlPath)
        let outDir = Path.GetDirectoryName(fullHtml)
        let htmlName = Path.GetFileName(fullHtml)
        Directory.CreateDirectory(outDir) |> ignore
        let adjustedPlan = { seqPlan with FileName = htmlName; Title = targetTitle + " — " + seqPlan.EntrySummary }
        let specName = Path.GetFileNameWithoutExtension(htmlName) + ".sequence.json"
        let jsonText = ArchifyEmitter.emitSequenceJson None None adjustedPlan
        let art = deliverNativeDiagram outDir archifyCli None "sequence" specName htmlName "showcase" jsonText
        if art.Succeeded then Ok art.HtmlPath
        else Error(art.Diagnostic |> Option.defaultValue "Sequence delivery failed")

    let private htmlEscape (s: string) : string =
        if isNull s then ""
        else
            s.Replace("&", "&amp;")
             .Replace("<", "&lt;")
             .Replace(">", "&gt;")
             .Replace("\"", "&quot;")

    // The manifest is the authority for a completed render. Older receipts without
    // an artifact list retain discovery by filename.
    let private rows (name: string) (root: System.Text.Json.JsonElement) =
        match root.TryGetProperty name with
        | true, array -> array.EnumerateArray() |> Seq.toList
        | _ -> []

    let private field (name: string) (row: System.Text.Json.JsonElement) =
        row.GetProperty(name).GetString() |> htmlEscape

    let private evidenceHtml root =
        let group name heading render =
            let items = rows name root |> List.map (fun row -> "<li>" + render row + "</li>")
            if List.isEmpty items then ""
            else "<strong class='section-name'>" + heading + "</strong><ul>" + String.concat "" items + "</ul>"

        [ group "projects" "Projects" (fun p ->
              sprintf "<strong>%s</strong> · %s<br>%s · %s"
                  (field "name" p) (field "language" p) (field "role" p) (field "boundaryOrigin" p))
          group "dataResources" "Data resources" (fun r ->
              sprintf """<button type="button" data-resource="%s">%s</button> · %s<br>%s · <code>%s</code>"""
                  (field "id" r)
                  (field "name" r) (field "store" r) (field "grade" r) (field "source" r))
          group "crossStoreLinks" "Store links" (fun l ->
              sprintf """<strong data-from="%s" data-to="%s">%s → %s</strong><br>%s · %s"""
                  (field "from" l) (field "to" l)
                  (field "from" l) (field "to" l) (field "mechanism" l) (field "grade" l)) ]
        |> String.concat "\n"

    let private describeView (filename: string) =
        let itemName () =
            match Path.GetFileNameWithoutExtension(filename).Split('-', 3) with
            | [| _; _; name |] -> name
            | _ -> Path.GetFileNameWithoutExtension(filename)
        match filename with
        | "explainer.html" -> Some(1, "L4", "Executive explainer", "Brief")
        | "overview.html" -> Some(0, "L0", "Architecture", "Map")
        | "flow-end-to-end.html" -> Some(2, "L1", "End-to-end dataflow", "Flow")
        | f when f.StartsWith("sequence-", StringComparison.Ordinal) -> Some(3, "L1", itemName (), "Sequence")
        | f when f.StartsWith("state-", StringComparison.Ordinal) -> Some(4, "L2", itemName (), "State")
        | "schema-storage.html" -> Some(5, "L2", "Storage schema", "ERD")
        | "workbench.html" -> Some(6, "L3", "Code analysis and 3D atlas", "Code")
        | _ -> None

    let private galleryCard (dir: string) =
        use doc = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(Path.Combine(dir, "loupe-atlas.json")))
        let root = doc.RootElement
        let title = field "title" root
        let counts = root.GetProperty("counts")
        let count (key: string) = counts.GetProperty(key).GetInt32()
        let folder = Path.GetFileName(dir) |> Uri.EscapeDataString
        let admitted =
            if root.TryGetProperty("artifacts") |> fst then
                rows "artifacts" root
                |> List.choose (fun a ->
                    if a.GetProperty("succeeded").GetBoolean() then Some(a.GetProperty("html").GetString())
                    else None)
                |> Set.ofList |> Some
            else None

        let views =
            Directory.GetFiles(dir, "*.html")
            |> Array.filter (fun path -> not (File.GetAttributes(path).HasFlag FileAttributes.ReparsePoint))
            |> Array.map Path.GetFileName
            |> Array.filter (fun name -> admitted |> Option.forall (Set.contains name))
            |> Array.choose (fun name ->
                describeView name
                |> Option.map (fun (rank, level, label, kind) ->
                    let url = "./" + folder + "/" + Uri.EscapeDataString name
                    let caption = level + " · " + htmlEscape label
                    let item =
                        sprintf """<li><a href="%s" target="loupe-stage" data-zoom="%s" data-system="%s"><span>%s</span><span class="zoom-tag">%s</span></a></li>"""
                            url level title caption kind
                    (rank, name), (url, title + " · " + caption), item))
            |> Array.sortBy (fun (key, _, _) -> key)

        match Array.tryHead views with
        | None -> None
        | Some(_, first, _) ->
            let links = views |> Array.map (fun (_, _, item) -> item) |> String.concat "\n"
            let stats =
                sprintf "%d projects · %d endpoints · %d unions · %d resources · %d links"
                    (count "projects") (count "endpoints") (count "domainUnions") (count "dataResources") (count "crossStoreLinks")
            let evidence = evidenceHtml root
            let stores = rows "dataResources" root |> List.map (field "store") |> List.distinct |> String.concat " · "
            let attributes =
                sprintf """data-projects="%d" data-endpoints="%d" data-resources="%d" data-stores="%s" """
                    (count "projects") (count "endpoints") (count "dataResources") stores
            let render expanded =
                sprintf """<details class="system-card" %sdata-system="%s"%s>
              <summary><span>%s</span><span class="badge-pass">%d views</span></summary>
              <p class="system-stats">%s</p>
              <ul class="zoom-links">%s</ul>
              <div class="evidence" hidden>%s</div>
            </details>""" attributes title (if expanded then " open" else "") title views.Length stats links evidence
            Some(first, render)

    /// Use the same shell as the offline browser journeys. Substitute trusted
    /// template slots before inserting escaped receipt content, exactly once.
    let deliverGallery (showcaseDir: string) (uiTemplateDir: string) : Result<string, string> =
        let fullDir = Path.GetFullPath(showcaseDir)
        let assets = [ "cff-evidence.css"; "cockpit.css"; "lineage.js"; "cockpit.js"; "welcome.html" ]
        let template name = Path.Combine(uiTemplateDir, name)
        let missing = "index.html" :: assets |> List.tryFind (template >> File.Exists >> not)
        if not (Directory.Exists fullDir) then Error("Showcase directory does not exist: " + fullDir)
        elif Option.isSome missing then Error("Missing viewer template: " + Option.get missing)
        else
            try
                let cards =
                    Directory.GetDirectories(fullDir)
                    |> Array.filter (fun d ->
                        not (File.GetAttributes(d).HasFlag FileAttributes.ReparsePoint)
                        && File.Exists(Path.Combine(d, "loupe-atlas.json")))
                    |> Array.sort
                    |> Array.choose galleryCard
                let shell = File.ReadAllText(template "index.html")
                match Array.tryHead cards, shell.Split([| "<!-- catalog-start -->"; "<!-- catalog-end -->" |], StringSplitOptions.None) with
                | None, _ -> Error("No delivered diagrams found in " + fullDir)
                | Some((url, label), _), [| start; _; finish |] ->
                    let content = cards |> Array.mapi (fun i (_, render) -> render (i < 2)) |> String.concat "\n"
                    let url, label = if cards.Length > 1 then "./welcome.html", "Loupe stage guide" else url, label
                    let tail =
                        finish.Replace("./welcome.html", url)
                              .Replace("Loupe Stage Guide · L4 · Overview stage guide", label)
                    let outIndex = Path.Combine(fullDir, "index.html")
                    for asset in assets do
                        File.Copy(template asset, Path.Combine(fullDir, asset), overwrite = true)
                    File.WriteAllText(outIndex, start + content + tail)
                    Ok outIndex
                | _ -> Error "Expected one catalog slot in the Loupe index template"
            with
            | :? System.Text.Json.JsonException
            | :? System.Collections.Generic.KeyNotFoundException
            | :? FormatException
            | :? InvalidOperationException as ex -> Error("Invalid Loupe atlas receipt: " + ex.Message)
            | :? IOException as ex -> Error("Cannot deliver gallery: " + ex.Message)
