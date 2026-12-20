namespace Loupe.Core

open System

/// Pure deterministic JSON & Markdown IR emitter for Archify schemas and Sonde OKF v3 probe skeletons.
module ArchifyEmitter =

    type JsonVal =
        | JNull
        | JBool of bool
        | JInt of int
        | JFloat of float
        | JStr of string
        | JArr of JsonVal list
        | JObj of (string * JsonVal) list

    let private escapeJsonString (s: string) : string =
        if isNull s then ""
        else
            s.ToCharArray()
            |> Array.collect (fun c ->
                match c with
                | '"' -> [| '\\'; '"' |]
                | '\\' -> [| '\\'; '\\' |]
                | '\b' -> [| '\\'; 'b' |]
                | '\f' -> [| '\\'; 'f' |]
                | '\n' -> [| '\\'; 'n' |]
                | '\r' -> [| '\\'; 'r' |]
                | '\t' -> [| '\\'; 't' |]
                | ch when int ch < 0x20 ->
                    (sprintf "\\u%04x" (int ch)).ToCharArray()
                | ch -> [| ch |])
            |> String

    let rec renderJson (indent: int) (v: JsonVal) : string =
        let pad = String(' ', indent)
        let innerPad = String(' ', indent + 2)
        match v with
        | JNull -> "null"
        | JBool true -> "true"
        | JBool false -> "false"
        | JInt n -> string n
        | JFloat f -> f.ToString("0.###", Globalization.CultureInfo.InvariantCulture)
        | JStr s -> "\"" + escapeJsonString s + "\""
        | JArr [] -> "[]"
        | JArr items ->
            let rendered = items |> List.map (fun item -> innerPad + renderJson (indent + 2) item)
            "[\n" + (String.concat ",\n" rendered) + "\n" + pad + "]"
        | JObj [] -> "{}"
        | JObj fields ->
            let rendered =
                fields
                |> List.map (fun (k, fv) ->
                    innerPad + "\"" + escapeJsonString k + "\": " + renderJson (indent + 2) fv)
            "{\n" + (String.concat ",\n" rendered) + "\n" + pad + "}"

    let toJsonText (v: JsonVal) : string =
        renderJson 0 v + "\n"

    let private verifiedSourcesJson (gitOpt: GitRepoMetadata option) (spans: SourceSpan list) : (string * JsonVal) list =
        match gitOpt with
        | Some git when git.HeadRevision.IsSome && git.RemoteUrl.IsSome ->
            let validSpans =
                spans
                |> List.filter (fun s -> git.CommittedPaths.Contains s.Path)
                |> List.distinctBy (fun s -> (s.Path, s.StartLine))
                |> List.truncate 3
            if validSpans.IsEmpty then []
            else
                [ "sources",
                  JArr(
                      validSpans
                      |> List.map (fun s ->
                          JObj
                              [ "path", JStr s.Path
                                "line", JInt s.StartLine
                                "end_line", JInt s.EndLine
                                "label", JStr s.Label ])
                  ) ]
        | _ -> []

    let private repositoryMetaField (gitOpt: GitRepoMetadata option) (hasAnyVerifiedSource: bool) : (string * JsonVal) list =
        match gitOpt, hasAnyVerifiedSource with
        | Some git, true when git.HeadRevision.IsSome && git.RemoteUrl.IsSome ->
            [ "repository",
              JObj
                  [ "url", JStr git.RemoteUrl.Value
                    "revision", JStr git.HeadRevision.Value
                    "link_mode", JStr "local-only" ] ]
        | _ -> []

    let private cardsJson (cards: SummaryCard list) : (string * JsonVal) list =
        if cards.IsEmpty then []
        else
            [ "cards",
              JArr(
                  cards
                  |> List.map (fun c ->
                      JObj
                          [ "dot", JStr c.Dot
                            "title", JStr c.Title
                            "items", JArr(c.Items |> List.map JStr) ])
              ) ]

    let emitOverviewArchitectureJson (gitOpt: GitRepoMetadata option) (plan: OverviewDiagramPlan) : string =
        let componentsJson =
            plan.Nodes
            |> List.map (fun n ->
                let srcFields = verifiedSourcesJson gitOpt n.Sources
                let drillFields =
                    if n.Drilldowns.IsEmpty then []
                    else
                        [ "drilldowns",
                          JArr(
                              n.Drilldowns
                              |> List.truncate 8
                              |> List.map (fun d ->
                                  JObj(
                                      [ "href", JStr d.FileName
                                        "label", JStr(if d.Label.Length > 76 then d.Label.Substring(0, 76) else d.Label) ]
                                      @ (match d.ArchifyDiagramType with
                                         | Some dt -> [ "diagram_type", JStr dt ]
                                         | None -> [])
                                  ))
                          ) ]
                let brandFields =
                    match n.Brand with
                    | Some b -> [ "brand", JStr b ]
                    | None -> []
                let expl =
                    if String.IsNullOrWhiteSpace n.Explanation then []
                    else
                        let bounded = if n.Explanation.Length > 1100 then n.Explanation.Substring(0, 1100) else n.Explanation
                        [ "explanation", JStr bounded ]

                JObj(
                    [ "id", JStr n.Id
                      "type", JStr n.ComponentType
                      "label", JStr n.Label
                      "sublabel", JStr n.Sublabel
                      "tag", JStr n.Tag
                      "emphasis", JBool n.Emphasis ]
                    @ brandFields
                    @ expl
                    @ drillFields
                    @ srcFields
                ))

        let hasVerified =
            plan.Nodes |> List.exists (fun n -> not (verifiedSourcesJson gitOpt n.Sources).IsEmpty)

        let doc =
            JObj(
                [ "schema_version", JInt 1
                  "diagram_type", JStr "architecture"
                  "meta",
                  JObj(
                      [ "title", JStr plan.Title
                        "subtitle", JStr plan.Subtitle
                        "output", JStr plan.FileName
                        "visual_preset", JStr "signal-flow"
                        "feedback_links", JBool false
                        "quality_profile", JStr "showcase" ]
                      @ repositoryMetaField gitOpt hasVerified
                  )
                  "layout", JObj [ "mode", JStr "auto" ]
                  "components", JArr componentsJson
                  "boundaries",
                  JArr(
                      plan.Boundaries
                      |> List.filter (fun b -> not b.MemberIds.IsEmpty)
                      |> List.map (fun b ->
                          JObj
                              [ "kind", JStr b.Kind
                                "label", JStr b.Label
                                "wraps", JArr(b.MemberIds |> List.map JStr) ])
                  )
                  "connections",
                  JArr(
                      plan.Connections
                      |> List.map (fun c ->
                          JObj(
                              [ "id", JStr c.Id
                                "from", JStr c.FromId
                                "to", JStr c.ToId
                                "variant", JStr c.Variant ]
                              @ (if String.IsNullOrWhiteSpace c.Label then [] else [ "label", JStr c.Label ])
                          ))
                  ) ]
                @ cardsJson plan.Cards
            )

        toJsonText doc

    let emitDataflowJson (gitOpt: GitRepoMetadata option) (parentHref: string) (plan: DataflowDiagramPlan) : string =
        let nodesJson =
            plan.Nodes
            |> List.map (fun n ->
                let srcFields = verifiedSourcesJson gitOpt n.Sources
                let brandFields =
                    match n.Brand with
                    | Some b -> [ "brand", JStr b ]
                    | None -> []
                let expl =
                    if String.IsNullOrWhiteSpace n.Explanation then []
                    else [ "explanation", JStr(if n.Explanation.Length > 1100 then n.Explanation.Substring(0, 1100) else n.Explanation) ]
                JObj(
                    [ "id", JStr n.Id
                      "type", JStr n.ComponentType
                      "label", JStr n.Label
                      "sublabel", JStr n.Sublabel
                      "tag", JStr n.Tag
                      "stage", JInt n.Stage
                      "row", JInt n.Row ]
                    @ brandFields
                    @ expl
                    @ srcFields
                ))

        let hasVerified =
            plan.Nodes |> List.exists (fun n -> not (verifiedSourcesJson gitOpt n.Sources).IsEmpty)

        let flowsJson =
            plan.Flows
            |> List.map (fun f ->
                let payloadField =
                    match f.PayloadSummary with
                    | Some summary ->
                        let sampleField =
                            if f.PayloadFields.IsEmpty then []
                            else
                                [ "sample",
                                  JObj(f.PayloadFields |> List.map (fun (k, t) -> (k, JStr t))) ]
                        [ "payload",
                          JObj(
                              [ "summary", JStr(if summary.Length > 220 then summary.Substring(0, 220) else summary)
                                "contentType", JStr "application/json" ]
                              @ sampleField
                          ) ]
                    | None -> []
                JObj(
                    [ "id", JStr f.Id
                      "from", JStr f.FromId
                      "to", JStr f.ToId
                      "label", JStr f.Label
                      "classification", JStr f.Classification
                      "variant", JStr f.Variant ]
                    @ payloadField
                ))

        let doc =
            JObj(
                [ "schema_version", JInt 1
                  "diagram_type", JStr "dataflow"
                  "meta",
                  JObj(
                      [ "title", JStr plan.Title
                        "output", JStr plan.FileName
                        "parentHref", JStr parentHref
                        "viewBox", JArr [ JInt 1120; JInt 780 ]
                        "animation", JStr "trace"
                        "visual_preset", JStr "signal-flow"
                        "feedback_links", JBool false
                        "quality_profile", JStr "showcase" ]
                      @ repositoryMetaField gitOpt hasVerified
                  )
                  "stages", JArr(plan.Stages |> List.map (fun s -> JObj [ "label", JStr s ]))
                  "nodes", JArr nodesJson
                  "flows", JArr flowsJson ]
                @ cardsJson plan.Cards
            )

        toJsonText doc

    let emitSequenceJson (gitOpt: GitRepoMetadata option) (parentHrefOpt: string option) (plan: SequenceDiagramPlan) : string =
        let participantsJson =
            plan.Participants
            |> List.map (fun p ->
                let srcFields = verifiedSourcesJson gitOpt p.Sources
                let brandFields =
                    match p.Brand with
                    | Some b -> [ "brand", JStr b ]
                    | None -> []
                let expl =
                    if String.IsNullOrWhiteSpace p.Explanation then []
                    else [ "explanation", JStr(if p.Explanation.Length > 1100 then p.Explanation.Substring(0, 1100) else p.Explanation) ]
                JObj(
                    [ "id", JStr p.Id
                      "type", JStr p.ComponentType
                      "label", JStr p.Label
                      "sublabel", JStr p.Sublabel ]
                    @ brandFields
                    @ expl
                    @ srcFields
                ))

        let hasVerified =
            plan.Participants |> List.exists (fun p -> not (verifiedSourcesJson gitOpt p.Sources).IsEmpty)

        let segmentsJson =
            plan.Segments
            |> List.map (fun seg ->
                JObj
                    [ "from", JInt seg.FromY
                      "to", JInt seg.ToY
                      "label", JStr seg.Label ])

        let messagesJson =
            plan.Messages
            |> List.map (fun m ->
                let payloadField =
                    match m.PayloadSummary with
                    | Some summary ->
                        let sampleField =
                            if m.PayloadFields.IsEmpty then []
                            else [ "sample", JObj(m.PayloadFields |> List.map (fun (k, t) -> (k, JStr t))) ]
                        [ "payload",
                          JObj(
                              [ "summary", JStr(if summary.Length > 220 then summary.Substring(0, 220) else summary)
                                "contentType", JStr "application/json" ]
                              @ sampleField
                          ) ]
                    | None -> []
                JObj(
                    [ "id", JStr m.Id
                      "from", JStr m.FromId
                      "to", JStr m.ToId
                      "y", JInt m.Y
                      "label", JStr m.Label
                      "variant", JStr m.Variant ]
                    @ payloadField
                ))

        let activationsJson =
            plan.Activations
            |> List.map (fun a ->
                JObj
                    [ "participant", JStr a.ParticipantId
                      "from", JInt a.FromY
                      "to", JInt a.ToY ])

        let viewHeight = max 560 (175 + (plan.Messages.Length * 62) + 120)
        let parentField =
            match parentHrefOpt with
            | Some ph when not (String.IsNullOrWhiteSpace ph) -> [ "parentHref", JStr ph ]
            | _ -> []

        let doc =
            JObj(
                [ "schema_version", JInt 1
                  "diagram_type", JStr "sequence"
                  "meta",
                  JObj(
                      [ "title", JStr plan.Title
                        "output", JStr plan.FileName
                        "column_fit", JStr "spread"
                        "viewBox", JArr [ JInt 1180; JInt viewHeight ]
                        "animation", JStr "trace"
                        "visual_preset", JStr "signal-flow"
                        "feedback_links", JBool false
                        "quality_profile", JStr "showcase" ]
                      @ parentField
                      @ repositoryMetaField gitOpt hasVerified
                  )
                  "participants", JArr participantsJson
                  "segments", JArr segmentsJson
                  "messages", JArr messagesJson
                  "activations", JArr activationsJson ]
                @ cardsJson plan.Cards
            )

        toJsonText doc

    let emitWorkbenchInputJson (sourceRoot: string) (graph: StitchedSystemGraph) (plan: LoupeAtlasPlan) : string =
        let filesJson =
            graph.Raw.SourceFiles
            |> List.distinctBy _.Path
            |> List.map (fun f ->
                JObj
                    [ "path", JStr f.Path
                      "sourceText", JStr f.SourceText
                      "loc", JInt f.LinesOfCode
                      "role", JStr f.Role ])

        let knownFiles =
            graph.Raw.SourceFiles
            |> List.map _.Path
            |> Set.ofList

        let importsJson =
            graph.Raw.FileDependencies
            |> List.filter (fun imp ->
                imp.FromFile <> imp.ToFile
                && knownFiles.Contains imp.FromFile
                && knownFiles.Contains imp.ToFile)
            |> List.distinctBy (fun imp -> (imp.FromFile, imp.ToFile, imp.Line))
            |> List.map (fun imp ->
                JObj
                    [ "from", JStr imp.FromFile
                      "to", JStr imp.ToFile
                      "specifier", JStr imp.Specifier
                      "kind", JStr "static"
                      "line", JInt (max 1 imp.Line)
                      "resolved", JBool true ])

        let functionsJson =
            graph.Raw.FunctionMetrics
            |> List.filter (fun fn -> knownFiles.Contains fn.File)
            |> List.map (fun fn ->
                let s = max 1 fn.StartLine
                let e = max s fn.EndLine
                let d = min e (max s fn.DeepestLine)
                JObj
                    [ "file", JStr fn.File
                      "name", JStr fn.Name
                      "qualname", JStr fn.QualName
                      "line", JInt s
                      "endLine", JInt e
                      "complexity", JInt (max 1 fn.Complexity)
                      "nesting", JInt (max 0 fn.Nesting)
                      "deepestLine", JInt d ])

        let sourceOnlyFiles =
            graph.Raw.SourceFiles
            |> List.filter (fun f -> f.Role = "source")
            |> List.distinctBy _.Path

        let distinctProjIds =
            sourceOnlyFiles
            |> List.map _.ProjectId
            |> List.distinct

        let toArchifyModuleId (groupKey: string) =
            let slug =
                System.Text.RegularExpressions.Regex.Replace(groupKey, "[^A-Za-z0-9_]+", "-")
                    .Trim('-')
                    .ToLowerInvariant()
            if String.IsNullOrEmpty slug then "module"
            elif Char.IsAsciiLetterOrDigit slug.[0] then slug
            else "module-" + slug

        let projNameById =
            graph.Raw.Projects
            |> List.map (fun p -> (p.Id, p.Name))
            |> Map.ofList

        // Use fine-grained <Project>/<FileStem> modules when <= 8 projects and <= 60 source files
        // so 2-6 project repos render rich 8-45 node 2D/3D Module Atlases instead of 2 coarse spheres!
        let useFileGranularity =
            distinctProjIds.Length <= 8 && sourceOnlyFiles.Length <= 60

        let groupEntries : (string * string * string list) list =
            if useFileGranularity then
                sourceOnlyFiles
                |> List.map (fun f ->
                    let projName = Map.tryFind f.ProjectId projNameById |> Option.defaultValue f.ProjectId
                    let fileStem = System.IO.Path.GetFileNameWithoutExtension(f.Path)
                    let groupKey = projName + "/" + fileStem
                    (f.ProjectId, groupKey, [ f.Path ]))
            else
                sourceOnlyFiles
                |> List.groupBy _.ProjectId
                |> List.map (fun (pid, fs) ->
                    let projName = Map.tryFind pid projNameById |> Option.defaultValue pid
                    (pid, projName, fs |> List.map _.Path |> List.distinct))

        let groupsJson =
            groupEntries
            |> List.map (fun (_, groupKey, paths) ->
                (groupKey, JArr(paths |> List.map JStr)))

        let projIdToModIds =
            groupEntries
            |> List.groupBy (fun (pid, _, _) -> pid)
            |> List.map (fun (pid, items) ->
                let modIds = items |> List.map (fun (_, gk, _) -> toArchifyModuleId gk) |> List.distinct
                (pid, modIds))
            |> Map.ofList

        let componentMapJson =
            plan.Overview.ComponentProjectIds
            |> List.choose (fun (compId, pids) ->
                let modIds =
                    pids
                    |> List.collect (fun pid -> Map.tryFind pid projIdToModIds |> Option.defaultValue [])
                    |> List.distinct
                if modIds.IsEmpty then None
                else Some(compId, JArr(modIds |> List.map JStr)))

        let doc =
            JObj
                [ "sourceRoot", JStr sourceRoot
                  "revision", JStr(graph.Raw.Git |> Option.bind _.HeadRevision |> Option.defaultValue "0000000000000000000000000000000000000000")
                  "repoUrl",
                  (match graph.Raw.Git |> Option.bind _.RemoteUrl with
                   | Some u -> JStr u
                   | None -> JNull)
                  "files", JArr filesJson
                  "imports", JArr importsJson
                  "functions", JArr functionsJson
                  "groups", JObj groupsJson
                  "componentMap", JObj componentMapJson ]

        toJsonText doc

    let emitLifecycleJson (gitOpt: GitRepoMetadata option) (parentHref: string) (plan: LifecycleDiagramPlan) : string =
        let statesJson =
            plan.States
            |> List.map (fun s ->
                let srcFields = verifiedSourcesJson gitOpt s.Sources
                let stepField =
                    match s.StepNumber with
                    | Some st -> [ "step", JStr st ]
                    | None -> []
                JObj(
                    [ "id", JStr s.Id
                      "type", JStr s.StateType
                      "label", JStr s.Label
                      "sublabel", JStr s.Sublabel
                      "tag", JStr s.Tag ]
                    @ stepField
                    @ srcFields
                ))

        let hasVerified =
            plan.States |> List.exists (fun s -> not (verifiedSourcesJson gitOpt s.Sources).IsEmpty)

        let doc =
            JObj(
                [ "schema_version", JInt 3
                  "diagram_type", JStr "lifecycle"
                  "meta",
                  JObj(
                      [ "title", JStr plan.Title
                        "output", JStr plan.FileName
                        "parentHref", JStr parentHref
                        "animation", JStr "trace"
                        "visual_preset", JStr "signal-flow"
                        "feedback_links", JBool false
                        "quality_profile", JStr "showcase" ]
                      @ repositoryMetaField gitOpt hasVerified
                  )
                  "mainPath", JArr(plan.MainPath |> List.map JStr)
                  "states", JArr statesJson
                  "transitions",
                  JArr(
                      plan.Transitions
                      |> List.map (fun tr ->
                          JObj
                              [ "id", JStr tr.Id
                                "from", JStr tr.FromId
                                "to", JStr tr.ToId
                                "label", JStr tr.Label
                                "variant", JStr tr.Variant ])
                  ) ]
                @ cardsJson plan.Cards
            )

        toJsonText doc

    let emitErdJson (parentHref: string) (plan: ErdDiagramPlan) : string =
        let _ = parentHref
        let entitiesJson =
            plan.Entities
            |> List.map (fun e ->
                let attrs =
                    e.Columns
                    |> List.map (fun c ->
                        let keyFields =
                            match c.KeyRole with
                            | PrimaryKey -> [ "key", JStr "pk" ]
                            | UniqueKey -> [ "key", JStr "uk" ]
                            | ForeignKey target ->
                                [ "key", JStr "fk"; "references", JStr target ]
                            | PrimaryAndForeignKey target ->
                                [ "key", JArr [ JStr "pk"; JStr "fk" ]; "references", JStr target ]
                            | OrdinaryColumn -> []
                        let cleanType =
                            let t = if String.IsNullOrWhiteSpace c.DataType then "text" else c.DataType
                            if t.Length > 36 then t.Substring(0, 36) else t
                        JObj(
                            [ "name", JStr c.Name
                              "type", JStr cleanType ]
                            @ keyFields
                        ))
                JObj
                    [ "id", JStr e.Id
                      "label", JStr e.Label
                      "tag", JStr e.DomainTag
                      "row", JInt e.Row
                      "col", JInt e.Col
                      "emphasis", JBool e.Emphasis
                      "attributes", JArr attrs ])

        let relsJson =
            plan.Relationships
            |> List.map (fun r ->
                JObj
                    [ "id", JStr r.Id
                      "from", JStr r.FromEntityId
                      "to", JStr r.ToEntityId
                      "label", JStr r.Label
                      "fromCardinality", JStr "many"
                      "toCardinality", JStr "one" ])

        let doc =
            JObj(
                [ "schema_version", JInt 1
                  "diagram_type", JStr "erd"
                  "meta",
                  JObj
                      [ "title", JStr plan.Title
                        "locale", JStr "en"
                        "output", JStr plan.FileName
                        "feedback_links", JBool false
                        "quality_profile", JStr plan.QualityProfile ]
                  "layout",
                  JObj
                      [ "mode", JStr "grid"
                        "gapX", JInt 76
                        "gapY", JInt 42 ]
                  "entities", JArr entitiesJson
                  "relationships", JArr relsJson ]
                @ cardsJson plan.Cards
            )

        toJsonText doc

    /// Sanitize prose for Archify Explainer Markdown (no bare <, >, or unescaped |).
    let private cleanExplainerText (s: string) : string =
        s.Replace("<", "[").Replace(">", "]").Replace("|", "\\|")

    /// Emits an Archify `candidate.archify.md` Executive Briefing embedding the native diagrams!
    let emitExplainerMarkdown
        (overviewJsonFile: string)
        (dataflowJsonFile: string)
        (plan: LoupeAtlasPlan)
        : string =
        let slug = Grouping.sanitizeId "loupe" (plan.WorkspaceTitle.ToLowerInvariant())
        let reasonsLines =
            plan.KeyReasons
            |> List.truncate 4
            |> List.map (fun r -> "- " + (r.Replace("<", "[").Replace(">", "]")))
            |> String.concat "\n"

        let storePanel =
            if plan.StoreSummaryRows.IsEmpty then
                [ "## Domain and Execution Inventory {#stores-panel}"
                  ""
                  "@facts"
                  sprintf "| Diagram Atlas | `%s`, `%s`%s |"
                      plan.Overview.FileName
                      plan.Dataflow.FileName
                      (if plan.Lifecycles.IsEmpty then "" else ", " + (plan.Lifecycles |> List.map (fun l -> "`" + l.FileName + "`") |> String.concat ", "))
                  sprintf "| Scope | %s |" (cleanExplainerText plan.ScopeStatement) ]
                |> String.concat "\n"
            else
                let rows =
                    plan.StoreSummaryRows
                    |> List.map (fun (tier, resources, grade) ->
                        let badge =
                            if grade = "exact" || grade = "sonde-verified" then sprintf "{good:%s}" grade
                            elif grade = "declared" then sprintf "{good:%s}" grade
                            else sprintf "{caution:%s}" grade
                        sprintf "| %s | `%s` | %s |" (cleanExplainerText tier) (resources.Replace("|", "/")) badge)
                    |> String.concat "\n"
                [ "## Polyglot Data and Messaging Tiers {#stores-panel}"
                  ""
                  "| Store Tier | Extracted Resources | Evidence Grade |"
                  "| --- | --- | --- |"
                  rows ]
                |> String.concat "\n"

        let atlasNavigationChecklist =
            let items =
                [ yield sprintf "- [ ] Inspect bird's-eye grouping and boundaries in `%s`" plan.Overview.FileName
                  yield sprintf "- [ ] Trace end-to-end payload flow in `%s`" plan.Dataflow.FileName
                  for lc in plan.Lifecycles do
                      yield sprintf "- [ ] Review closed state transitions in `%s` (`%s`)" lc.FileName lc.DomainTypeName
                  match plan.Erd with
                  | Some erd -> yield sprintf "- [ ] Verify storage columns and foreign keys in `%s`" erd.FileName
                  | None -> () ]
            String.concat "\n" items

        [ sprintf "# How is %s structured end to end? {#%s}" (plan.WorkspaceTitle.Replace("<", "[").Replace(">", "]")) slug
          ""
          plan.ConclusionSummary.Replace("<", "[").Replace(">", "]")
          ""
          reasonsLines
          ""
          sprintf "@answer scope=\"%s\"" (plan.ScopeStatement.Replace("\"", "'").Replace("<", "[").Replace(">", "]"))
          "@meta locale=en style=clean"
          ""
          "## Bird's-Eye Architecture Map {#overview-panel}"
          ""
          sprintf "@diagram architecture id=birdseye-map source=%s title=\"%s\""
              overviewJsonFile
              (plan.Overview.Title.Replace("\"", "'").Replace("<", "[").Replace(">", "]"))
          ""
          "## End-to-End Business and Data Flow {#dataflow-panel}"
          ""
          sprintf "@diagram dataflow id=lineage-flow source=%s title=\"%s\""
              dataflowJsonFile
              (plan.Dataflow.Title.Replace("\"", "'").Replace("<", "[").Replace(">", "]"))
          ""
          storePanel
          ""
          "## Human Review Checklist {#review-checklist}"
          ""
          atlasNavigationChecklist
          "" ]
        |> String.concat "\n"

    /// Emits a strictly read-only Sonde OKF v3 probe bundle skeleton from the discovered system graph.
    let emitSondeProbeSkeleton (graph: StitchedSystemGraph) : string =
        let pgTables =
            graph.MergedResources
            |> List.choose (fun r ->
                match r.Detail with
                | RelationalTable(s, t, _, _) when r.Store = Postgres -> Some(s + "." + t)
                | _ -> None)
            |> List.truncate 3

        let kafkaTopics =
            graph.MergedResources
            |> List.choose (fun r ->
                match r.Detail with
                | KafkaTopic(topic, _) -> Some topic
                | _ -> None)
            |> List.truncate 2

        let osIndices =
            graph.MergedResources
            |> List.choose (fun r ->
                match r.Detail with
                | OpenSearchIndex(idx, _, _, _, _) -> Some idx
                | _ -> None)
            |> List.truncate 2

        let valkeyPrefixes =
            graph.MergedResources
            |> List.choose (fun r ->
                match r.Detail with
                | ValkeyKeyspace(p, _, _) -> Some p
                | _ -> None)
            |> List.truncate 2

        [ yield sprintf "# Sonde Read-Only Reconciliation Skeleton — %s" graph.Raw.Title
          yield ""
          yield "> Auto-generated by **Loupe** from static Typed-AST and Hydra contracts."
          yield "> Preflight requirement: verify `transaction_read_only = on` on SQL sessions and never join a consumer group or commit offsets on Kafka."
          yield ""
          if not pgTables.IsEmpty then
              yield "## 1. PostgreSQL Authority Snapshot (Read-Only)"
              yield ""
              yield "```sql probe=pg_authority target=postgres mode=read-only"
              for tbl in pgTables do
                  yield sprintf "SELECT COUNT(*) AS row_count FROM %s;" tbl
              yield "```"
              yield ""
          if not kafkaTopics.IsEmpty then
              yield "## 2. Apache Kafka Watermark & Tail Inspection (No Consumer Group / No Offset Commit)"
              yield ""
              for topic in kafkaTopics do
                  yield sprintf "- Topic: `%s` (inspect via partition `Assign` + `QueryWatermarkOffsets` only)" topic
              yield ""
          if not osIndices.IsEmpty then
              yield "## 3. OpenSearch Projection Count & Mapping Check"
              yield ""
              for idx in osIndices do
                  yield sprintf "- `GET /%s/_count` and `GET /%s/_mapping`" idx idx
              yield ""
          if not valkeyPrefixes.IsEmpty then
              yield "## 4. Valkey Hot Keyspace & LSN Monotonicity Check"
              yield ""
              for kp in valkeyPrefixes do
                  yield sprintf "- Read-only `GET %s:<sample-id>` (verify `as_of_lsn` <= PostgreSQL WAL LSN)" kp
              yield ""
          if pgTables.IsEmpty && kafkaTopics.IsEmpty && osIndices.IsEmpty && valkeyPrefixes.IsEmpty then
              yield "No external stateful data stores detected; verify deterministic domain invariants via property-based tests."
          yield "" ]
        |> String.concat "\n"
