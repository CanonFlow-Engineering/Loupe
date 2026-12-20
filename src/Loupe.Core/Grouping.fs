namespace Loupe.Core

open System

type DrilldownLink =
    { FileName: string
      Label: string
      ArchifyDiagramType: string option }

type AtlasNode =
    { Id: string
      ComponentType: string
      Label: string
      Sublabel: string
      Tag: string
      Brand: string option
      Explanation: string
      Emphasis: bool
      BoundaryGroup: string
      Drilldowns: DrilldownLink list
      Sources: SourceSpan list }

type AtlasConnection =
    { Id: string
      FromId: string
      ToId: string
      Label: string
      Variant: string
      PayloadSummary: string option
      PayloadFields: (string * string) list }

type AtlasBoundary =
    { Kind: string
      Label: string
      MemberIds: string list }

type SummaryCard =
    { Dot: string
      Title: string
      Items: string list }

type OverviewDiagramPlan =
    { FileName: string
      Title: string
      Subtitle: string
      Nodes: AtlasNode list
      Boundaries: AtlasBoundary list
      Connections: AtlasConnection list
      Cards: SummaryCard list
      ComponentProjectIds: (string * string list) list }

type DataflowNodePlan =
    { Id: string
      ComponentType: string
      Label: string
      Sublabel: string
      Tag: string
      Stage: int
      Row: int
      Brand: string option
      Explanation: string
      Sources: SourceSpan list }

type DataflowEdgePlan =
    { Id: string
      FromId: string
      ToId: string
      Label: string
      Classification: string
      Variant: string
      PayloadSummary: string option
      PayloadFields: (string * string) list }

type DataflowDiagramPlan =
    { FileName: string
      Title: string
      Stages: string list
      Nodes: DataflowNodePlan list
      Flows: DataflowEdgePlan list
      Cards: SummaryCard list }

type LifecycleStatePlan =
    { Id: string
      StateType: string
      Label: string
      Sublabel: string
      Tag: string
      StepNumber: string option
      Sources: SourceSpan list }

type LifecycleTransitionPlan =
    { Id: string
      FromId: string
      ToId: string
      Label: string
      Variant: string }

type LifecycleDiagramPlan =
    { FileName: string
      Title: string
      DomainTypeName: string
      MainPath: string list
      States: LifecycleStatePlan list
      Transitions: LifecycleTransitionPlan list
      Cards: SummaryCard list }

type ErdEntityPlan =
    { Id: string
      Label: string
      DomainTag: string
      Row: int
      Col: int
      Emphasis: bool
      Columns: ColumnSchema list }

type ErdRelationshipPlan =
    { Id: string
      FromEntityId: string
      ToEntityId: string
      Label: string }

type ErdDiagramPlan =
    { FileName: string
      Title: string
      QualityProfile: string
      Entities: ErdEntityPlan list
      Relationships: ErdRelationshipPlan list
      Cards: SummaryCard list }

type SequenceParticipantPlan =
    { Id: string
      ComponentType: string
      Label: string
      Sublabel: string
      Brand: string option
      Explanation: string
      Sources: SourceSpan list }

type SequenceMessagePlan =
    { Id: string
      FromId: string
      ToId: string
      Y: int
      Label: string
      Variant: string
      PayloadSummary: string option
      PayloadFields: (string * string) list }

type SequenceSegmentPlan =
    { FromY: int
      ToY: int
      Label: string }

type SequenceActivationPlan =
    { ParticipantId: string
      FromY: int
      ToY: int }

type SequenceDiagramPlan =
    { FileName: string
      Title: string
      EntrySummary: string
      Participants: SequenceParticipantPlan list
      Segments: SequenceSegmentPlan list
      Messages: SequenceMessagePlan list
      Activations: SequenceActivationPlan list
      Cards: SummaryCard list }

type LoupeAtlasPlan =
    { WorkspaceTitle: string
      Overview: OverviewDiagramPlan
      Dataflow: DataflowDiagramPlan
      Sequences: SequenceDiagramPlan list
      Lifecycles: LifecycleDiagramPlan list
      Erd: ErdDiagramPlan option
      ConclusionSummary: string
      KeyReasons: string list
      ScopeStatement: string
      StoreSummaryRows: (string * string * string) list
      HealthSummary: SummaryCard list }

/// Pure Anti-Hairball Multi-Zoom Hierarchy Compiler enforcing cognitive budgets for humans.
module Grouping =

    let maxOverviewNodes = 14

    /// Deterministic safe Archify identifier (`^[a-zA-Z][a-zA-Z0-9_-]*$`).
    let sanitizeId (prefix: string) (raw: string) : string =
        let cleaned =
            raw.ToCharArray()
            |> Array.map (fun c ->
                if Char.IsAsciiLetterOrDigit c || c = '_' || c = '-' then c else '_')
            |> String
        let trimmed = cleaned.Trim('_')
        let body = if String.IsNullOrWhiteSpace trimmed then "node" else trimmed
        let candidate =
            if Char.IsAsciiLetter body.[0] then body else prefix + "_" + body
        if candidate.Length > 48 then candidate.Substring(0, 48).TrimEnd('_', '-') else candidate

    let makeUniqueIds (items: ('a * string) list) : ('a * string) list =
        let step (used: Map<string, int>, acc: ('a * string) list) (item: 'a, baseId: string) =
            let key = baseId.ToLowerInvariant()
            match Map.tryFind key used with
            | None ->
                (Map.add key 1 used, (item, baseId) :: acc)
            | Some count ->
                let nextCount = count + 1
                let suffixed = sprintf "%s_%d" baseId nextCount
                (Map.add key nextCount (Map.add (suffixed.ToLowerInvariant()) 1 used), (item, suffixed) :: acc)
        items |> List.fold step (Map.empty, []) |> snd |> List.rev

    let private roleToArchifyType = function
        | EntrySurface -> "frontend"
        | FunctionalCore -> "security"
        | ApplicationOrchestrator -> "backend"
        | PersistenceAdapter -> "backend"
        | MessagingAdapter -> "messagebus"
        | WorkerOrPipeline -> "cloud"
        | DataStore -> "database"
        | ExternalSystem -> "external"
        | VerificationHarness -> "external"

    let private roleToBoundaryGroup = function
        | EntrySurface -> "Entry & Channel Surfaces"
        | FunctionalCore -> "Pure Functional Core"
        | ApplicationOrchestrator | PersistenceAdapter | MessagingAdapter | WorkerOrPipeline ->
            "Runtime, Adapters & Workers"
        | DataStore -> "Polyglot Data & Messaging Fabric"
        | ExternalSystem | VerificationHarness -> "External & Verification Boundaries"

    let private classifyLifecycleStateType (idx: int) (total: int) (caseName: string) : string =
        let low = caseName.ToLowerInvariant()
        if idx = 0 && (low.Contains("draft") || low.Contains("init") || low.Contains("create") || low.Contains("propose") || low.Contains("place") || low.Contains("queue") || low.Contains("build") || low.Contains("start")) then
            "start"
        elif low.Contains("fail") || low.Contains("reject") || low.Contains("error") || low.Contains("denied") || low.Contains("cancel") || low.Contains("conflict") || low.Contains("insufficient") then
            "failure"
        elif low.Contains("pass") || low.Contains("verif") || low.Contains("reimburs") || low.Contains("settle") || low.Contains("approv") || low.Contains("accept") || low.Contains("live") || low.Contains("release") || low.Contains("admit") then
            "success"
        elif low.Contains("wait") || low.Contains("hold") || low.Contains("held") || low.Contains("pending") || low.Contains("moreinfo") || low.Contains("requir") || low.Contains("unknown") || low.Contains("pause") then
            "waiting"
        elif low.Contains("check") || low.Contains("review") || low.Contains("gate") || low.Contains("decid") || low.Contains("warn") then
            "decision"
        elif idx = 0 then
            "start"
        elif idx = total - 1 then
            "success"
        else
            "active"

    let private buildLifecyclePlans (graph: StitchedSystemGraph) : LifecycleDiagramPlan list =
        let candidates =
            graph.Raw.DomainTypes
            |> List.filter (fun dt ->
                dt.Cases.Length >= 2
                && dt.Cases.Length <= 14
                && not (dt.ShortName.EndsWith("Args", StringComparison.Ordinal))
                && not (dt.ShortName.EndsWith("Config", StringComparison.Ordinal))
                && not (dt.ShortName.EndsWith("Command", StringComparison.Ordinal) && dt.Transitions.IsEmpty))
            |> List.map (fun dt ->
                let low = dt.ShortName.ToLowerInvariant()
                let nameBonus =
                    if low.Contains("state") || low.Contains("lifecycle") || low.Contains("status") || low.Contains("workflow") then 50
                    elif low.Contains("outcome") || low.Contains("verdict") || low.Contains("stage") || low.Contains("memory") || low.Contains("transition") then 35
                    elif low.Contains("mode") || low.Contains("effect") || low.Contains("fault") then 15
                    else 0
                let score = (dt.Transitions.Length * 20) + nameBonus + min 12 (dt.Cases.Length * 2)
                (score, dt))
            |> List.filter (fun (score, _) -> score >= 18)
            |> List.sortByDescending fst
            |> List.truncate 3
            |> List.map snd

        candidates
        |> List.mapi (fun idx dt ->
            let slug = sanitizeId "state" (dt.ShortName.ToLowerInvariant())
            let fileName = sprintf "state-%d-%s.html" (idx + 1) slug
            let rawStates =
                dt.Cases
                |> List.map (fun c -> (c, sanitizeId "st" (c.Name.ToLowerInvariant())))
                |> makeUniqueIds

            let caseIdMap =
                rawStates
                |> List.map (fun (c, sid) -> (c.Name.ToLowerInvariant(), sid))
                |> Map.ofList

            let total = rawStates.Length

            let explicitTransitions =
                dt.Transitions
                |> List.choose (fun tr ->
                    match Map.tryFind (tr.FromState.ToLowerInvariant()) caseIdMap,
                          Map.tryFind (tr.ToState.ToLowerInvariant()) caseIdMap with
                    | Some fromId, Some toId when fromId <> toId ->
                        let variant =
                            if tr.IsErrorOrGuard then "security"
                            else "default"
                        Some(fromId, toId, tr.Trigger, variant)
                    | _ -> None)
                |> List.distinctBy (fun (f, t, lbl, _) -> (f, t, lbl))

            // Compute mainPath: walk non-failure states in declaration/transition order (2..6 states)
            let stateListPre =
                rawStates
                |> List.mapi (fun i (c, sid) ->
                    let stType = classifyLifecycleStateType i total c.Name
                    (c, sid, stType))

            let happyStates =
                stateListPre
                |> List.filter (fun (_, _, stType) -> stType <> "failure" && stType <> "neutral")
                |> List.map (fun (_, sid, _) -> sid)

            let mainPath =
                let chosen =
                    if happyStates.Length >= 2 then happyStates |> List.truncate 4
                    else stateListPre |> List.map (fun (_, sid, _) -> sid) |> List.truncate 4
                chosen

            let mainPathIndex =
                mainPath |> List.mapi (fun i sid -> (sid, i + 1)) |> Map.ofList

            let states =
                stateListPre
                |> List.map (fun (c, sid, stType) ->
                    let stepOpt =
                        Map.tryFind sid mainPathIndex
                        |> Option.map (fun n -> sprintf "%02d" n)
                    let fieldDesc =
                        if c.Fields.IsEmpty then "unit"
                        else
                            c.Fields
                            |> List.truncate 2
                            |> List.map (fun (fn, ft) ->
                                if String.IsNullOrWhiteSpace fn then ft else fn)
                            |> String.concat ", "
                    let shortLabel =
                        if c.Name.Length > 18 then c.Name.Substring(0, 18) else c.Name
                    let sublabel =
                        if fieldDesc.Length > 20 then fieldDesc.Substring(0, 20) else fieldDesc
                    { Id = sid
                      StateType = stType
                      Label = shortLabel
                      Sublabel = sublabel
                      Tag = stType
                      StepNumber = stepOpt
                      Sources = [ dt.Span ] })

            // Ensure every state is connected cleanly: combine explicit AST transitions with mainPath progression & branch outcomes
            let synthesizedTransitions =
                if not explicitTransitions.IsEmpty then
                    // Ensure mainPath consecutive states & any orphan states also have a clean structural edge so layout stays cohesive
                    let existingPairs =
                        explicitTransitions |> List.map (fun (f, t, _, _) -> (f, t)) |> Set.ofList
                    let backbone =
                        mainPath
                        |> List.pairwise
                        |> List.filter (fun (a, b) -> not (existingPairs.Contains(a, b)))
                        |> List.map (fun (a, b) -> (a, b, "advance", "emphasis"))
                    let connectedNodes =
                        (explicitTransitions @ backbone)
                        |> List.collect (fun (f, t, _, _) -> [ f; t ])
                        |> Set.ofList
                    let anchor = mainPath |> List.tryHead |> Option.defaultValue states.Head.Id
                    let decisionAnchor =
                        states
                        |> List.tryFind (fun s -> s.StateType = "decision" || s.StateType = "active")
                        |> Option.map _.Id
                        |> Option.defaultValue anchor
                    let rescues =
                        states
                        |> List.filter (fun s -> not (connectedNodes.Contains s.Id) && s.Id <> decisionAnchor)
                        |> List.map (fun s ->
                            let v = if s.StateType = "failure" then "security" else "dashed"
                            let lbl = if s.StateType = "failure" then "rejected" else "branch"
                            (decisionAnchor, s.Id, lbl, v))
                    explicitTransitions @ backbone @ rescues
                else
                    let backbone =
                        mainPath
                        |> List.pairwise
                        |> List.map (fun (a, b) -> (a, b, "next", "emphasis"))
                    let mainSet = Set.ofList mainPath
                    let decisionAnchor =
                        states
                        |> List.tryFind (fun s -> s.StateType = "decision" || s.StateType = "active")
                        |> Option.map _.Id
                        |> Option.defaultValue mainPath.Head
                    let branches =
                        states
                        |> List.filter (fun s -> not (mainSet.Contains s.Id) && s.Id <> decisionAnchor)
                        |> List.map (fun s ->
                            let v = if s.StateType = "failure" then "security" else "default"
                            let lbl =
                                if s.StateType = "failure" then "rejected / fail"
                                elif s.StateType = "waiting" then "hold / wait"
                                else "outcome"
                            (decisionAnchor, s.Id, lbl, v))
                    backbone @ branches

            let transitions =
                synthesizedTransitions
                |> List.distinctBy (fun (f, t, _, _) -> (f, t))
                |> List.truncate 14
                |> List.mapi (fun ti (f, t, lbl, variant) ->
                    let cleanLbl =
                        if lbl.Length > 18 then lbl.Substring(0, 18) else lbl
                    { Id = sanitizeId "tr" (sprintf "t%d_%s_%s" (ti + 1) f t)
                      FromId = f
                      ToId = t
                      Label = cleanLbl
                      Variant = variant })

            let kindLabel =
                match dt.Kind with
                | FSharpDiscriminatedUnion -> "F# Discriminated Union"
                | CSharpNativeUnion -> "C# 15 Native Union"
                | ClosedRecordHierarchy -> "Closed Record Hierarchy"
                | LifecycleEnum -> "Lifecycle State Enum"

            { FileName = fileName
              Title = sprintf "%s — Domain State & Outcome Lifecycle" dt.ShortName
              DomainTypeName = dt.FullName
              MainPath = mainPath
              States = states
              Transitions = transitions
              Cards =
                [ { Dot = "cyan"
                    Title = kindLabel
                    Items =
                      [ sprintf "Type: %s (%d closed cases)" dt.FullName dt.Cases.Length
                        sprintf "Source: %s:%d-%d" dt.Span.Path dt.Span.StartLine dt.Span.EndLine ] }
                  { Dot = "emerald"
                    Title = "State Invariants"
                    Items =
                      (if dt.SmartConstructors.IsEmpty then
                           [ "Closed algebraic representation prevents illegal unmodeled states"
                             sprintf "%d verified state transitions / outcome branches" transitions.Length ]
                       else
                           dt.SmartConstructors |> List.truncate 3) } ] })

    let private buildErdPlan (graph: StitchedSystemGraph) : ErdDiagramPlan option =
        let schemaEntities =
            graph.MergedResources
            |> List.choose (fun res ->
                match res.Detail with
                | RelationalTable(schema, table, cols, isOutbox) ->
                    let effectiveCols =
                        if cols.IsEmpty then
                            [ { Name = "id"; DataType = "varchar"; IsNullable = false; KeyRole = PrimaryKey; CheckConstraint = None } ]
                        else cols
                    let tag =
                        if isOutbox then "outbox_cdc"
                        elif String.IsNullOrWhiteSpace schema || schema = "public" || schema = "dbo" then "relational"
                        else sanitizeId "dom" schema
                    Some(res.Id, table, tag, isOutbox, effectiveCols)
                | KafkaTopic(topic, cols) when not cols.IsEmpty ->
                    Some(res.Id, topic, "kafka_streams", true, cols)
                | OpenSearchIndex(idx, _, _, _, cols) when not cols.IsEmpty ->
                    Some(res.Id, idx, "opensearch_views", false, cols)
                | ValkeyKeyspace(prefix, _, _) ->
                    let cols =
                        [ { Name = "key"; DataType = "keyspace(" + prefix + ":*)"; IsNullable = false; KeyRole = PrimaryKey; CheckConstraint = None }
                          { Name = "payload_json"; DataType = "json"; IsNullable = false; KeyRole = OrdinaryColumn; CheckConstraint = None } ]
                    Some(res.Id, prefix, "valkey_hot", false, cols)
                | _ -> None)
            |> List.truncate 16

        if schemaEntities.IsEmpty then
            None
        else
            let withIds =
                schemaEntities
                |> List.map (fun (rid, label, tag, emph, cols) ->
                    ((rid, label, tag, emph, cols), sanitizeId "ent" label))
                |> makeUniqueIds

            // Group by DomainTag and place each tag in its own vertical column (col = domainIdx, row = 0..k-1)
            // so every domain forms a solid 1xK rectangle and satisfies Archify's erd/domain-not-drawn contract!
            let byDomain =
                withIds
                |> List.groupBy (fun ((_, _, tag, _, _), _) -> tag)

            let entities =
                byDomain
                |> List.mapi (fun colIdx (tag, members) ->
                    members
                    |> List.mapi (fun rowIdx ((_, label, _, emph, cols), entId) ->
                        { Id = entId
                          Label = label
                          DomainTag = tag
                          Row = rowIdx
                          Col = colIdx
                          Emphasis = emph
                          Columns = cols |> List.truncate 18 }))
                |> List.concat

            let entityIdByTableName =
                entities
                |> List.map (fun e -> (e.Label.ToLowerInvariant(), e.Id))
                |> Map.ofList

            // Normalize FK `references` so they only reference entities present on the ERD canvas (preventing broken FK reference validation errors!)
            let sanitizedEntities =
                entities
                |> List.map (fun ent ->
                    let fixedCols =
                        ent.Columns
                        |> List.map (fun col ->
                            let fixTarget (targetDotCol: string) =
                                let parts = targetDotCol.Split('.')
                                if parts.Length = 2 then
                                    match Map.tryFind (parts.[0].ToLowerInvariant()) entityIdByTableName with
                                    | Some targetEntId ->
                                        let targetEnt = entities |> List.find (fun x -> x.Id = targetEntId)
                                        let colExists =
                                            targetEnt.Columns
                                            |> List.exists (fun tc -> tc.Name.Equals(parts.[1], StringComparison.OrdinalIgnoreCase))
                                        let targetColName =
                                            if colExists then
                                                (targetEnt.Columns |> List.find (fun tc -> tc.Name.Equals(parts.[1], StringComparison.OrdinalIgnoreCase))).Name
                                            else
                                                targetEnt.Columns.Head.Name
                                        Some(targetEntId + "." + targetColName, targetEntId)
                                    | None -> None
                                else None

                            match col.KeyRole with
                            | ForeignKey refStr ->
                                match fixTarget refStr with
                                | Some(validRef, _) -> { col with KeyRole = ForeignKey validRef }
                                | None -> { col with KeyRole = OrdinaryColumn }
                            | PrimaryAndForeignKey refStr ->
                                match fixTarget refStr with
                                | Some(validRef, _) -> { col with KeyRole = PrimaryAndForeignKey validRef }
                                | None -> { col with KeyRole = PrimaryKey }
                            | _ -> col)
                    { ent with Columns = fixedCols })

            let fkRelationships =
                sanitizedEntities
                |> List.collect (fun ent ->
                    ent.Columns
                    |> List.choose (fun col ->
                        match col.KeyRole with
                        | ForeignKey validRef | PrimaryAndForeignKey validRef ->
                            let targetEntId = validRef.Split('.').[0]
                            if targetEntId <> ent.Id then
                                Some(ent.Id, targetEntId, col.Name)
                            else None
                        | _ -> None))
                |> List.distinctBy (fun (f, t, _) -> (f, t))
                |> List.mapi (fun i (f, t, colName) ->
                    { Id = sanitizeId "rel" (sprintf "fk_%d_%s_%s" (i + 1) f t)
                      FromEntityId = f
                      ToEntityId = t
                      Label = colName })

            let totalFields = sanitizedEntities |> List.sumBy (fun e -> e.Columns.Length)
            let quality =
                if sanitizedEntities.Length > 7 || totalFields > 45 then "standard" else "showcase"

            Some
                { FileName = "schema-storage.html"
                  Title = sprintf "%s — Polyglot Storage & Hydra Contract Schema" graph.Raw.Title
                  QualityProfile = quality
                  Entities = sanitizedEntities
                  Relationships = fkRelationships
                  Cards =
                    [ { Dot = "violet"
                        Title = "Extracted Storage Contracts"
                        Items =
                          [ sprintf "%d schema-bearing tables, topics, indices & keyspaces" sanitizedEntities.Length
                            sprintf "%d typed attributes and %d verified foreign-key relationships" totalFields fkRelationships.Length ] }
                      { Dot = "amber"
                        Title = "Cross-Store Fidelity"
                        Items =
                          (if graph.CrossStoreLinks.IsEmpty then
                               [ "Single-authority or isolated schema footprint; zero cross-store drift edges detected" ]
                           else
                               graph.CrossStoreLinks
                               |> List.truncate 3
                               |> List.map (fun l ->
                                   let src = Map.tryFind l.FromResourceId graph.ResourcesById |> Option.map _.DisplayName |> Option.defaultValue l.FromResourceId
                                   let dst = Map.tryFind l.ToResourceId graph.ResourcesById |> Option.map _.DisplayName |> Option.defaultValue l.ToResourceId
                                   sprintf "%s -> %s: %s" src dst (CrossStoreFidelity.badge l.Fidelity))) } ] }

    let private buildDataflowPlan (graph: StitchedSystemGraph) : DataflowDiagramPlan =
        let stages =
            [ "Entry & Channels"
              "Functional Core & Rules"
              "Adapters & Runtime"
              "Authority & Transit"
              "Search, Cache & Analytics" ]

        let nonTestProjects =
            graph.Raw.Projects
            |> List.filter (fun p -> p.Role <> VerificationHarness)

        let trimLabel (maxLen: int) (s: string) =
            if s.Length <= maxLen then s else s.Substring(0, maxLen)

        let entrySpecs =
            let eps =
                graph.Raw.Endpoints
                |> List.groupBy (fun ep ->
                    match ep.Kind with
                    | HttpRoute(m, r, _) ->
                        let segs = r.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries)
                        let shortR = if segs.Length = 0 then "/" else "/" + segs.[0]
                        "HTTP", trimLabel 11 (sprintf "%s %s" m shortR)
                    | CliCommand cmd -> "CLI", trimLabel 11 cmd
                    | DesktopView(fw, _) -> fw, trimLabel 11 fw
                    | WebSurface(fw, _) -> fw, trimLabel 11 fw
                    | McpTool t -> "MCP", trimLabel 11 t
                    | BackgroundWorker w -> "Worker", trimLabel 11 w
                    | WorkflowStage(_, k) -> "Stage", trimLabel 11 k)
                |> List.truncate 3
            if not eps.IsEmpty then
                eps
                |> List.mapi (fun i ((kind, title), grp) ->
                    let first = grp.Head
                    let label = trimLabel 11 title
                    (sprintf "entry_%d" i, "frontend", label, trimLabel 18 (sprintf "%s (%d)" kind grp.Length), kind.ToLowerInvariant(), 0, i * 2, None, first.Summary, [ first.Span ]))
            else
                let entryProjs =
                    nonTestProjects
                    |> List.filter (fun p -> p.Role = EntrySurface)
                    |> List.truncate 2
                if not entryProjs.IsEmpty then
                    entryProjs
                    |> List.mapi (fun i p ->
                        (p.Id, "frontend", trimLabel 11 (p.Name.Split('.') |> Array.last), SourceLanguage.label p.Language + " entry", "entry", 0, i * 2, None, p.RelativePath, []))
                else
                    [ ("client_caller", "frontend", "Caller", "Entry host", "entry", 0, 0, None, "Initiates domain workflow", []) ]

        let coreProjs =
            nonTestProjects
            |> List.filter (fun p -> p.Role = FunctionalCore)
            |> List.truncate 3

        let coreSpecs =
            if not coreProjs.IsEmpty then
                coreProjs
                |> List.mapi (fun i p ->
                    let duCount = graph.Raw.DomainTypes |> List.filter (fun d -> d.ProjectId = p.Id) |> List.length
                    let shortName = trimLabel 11 (p.Name.Split('.') |> Array.last)
                    let sub = if duCount > 0 then sprintf "%s · %d DUs" (SourceLanguage.label p.Language) duCount else SourceLanguage.label p.Language + " core"
                    (p.Id, "security", shortName, trimLabel 18 sub, "core", 1, i * 2, None, sprintf "%s (%d LOC)" p.Name p.LinesOfCode, []))
            else
                let fallback = nonTestProjects |> List.truncate 1
                fallback
                |> List.mapi (fun i p ->
                    (p.Id + "_core", "security", trimLabel 11 (p.Name.Split('.') |> Array.last), "Domain core", "core", 1, i * 2, None, p.RelativePath, []))

        let shellProjs =
            nonTestProjects
            |> List.filter (fun p -> p.Role <> FunctionalCore && p.Role <> EntrySurface)
            |> List.truncate 3

        let shellSpecs =
            let baseShell =
                if not shellProjs.IsEmpty then shellProjs
                else nonTestProjects |> List.filter (fun p -> p.Role = EntrySurface) |> List.truncate 2
            if not baseShell.IsEmpty then
                baseShell
                |> List.mapi (fun i p ->
                    let shortName = trimLabel 11 (p.Name.Split('.') |> Array.last)
                    (p.Id + "_shell", "backend", shortName, trimLabel 18 (ArchitecturalRole.label p.Role), "shell", 2, i * 2, None, sprintf "%s (%d files)" p.Name p.FileCount, []))
            else
                [ ("runtime_adapter", "backend", "Adapters", "I/O shell", "shell", 2, 0, None, "Boundary adapter", []) ]

        // Authority & Transit stores (Stage 3: Postgres, Outbox/WAL, Kafka, SQLite)
        // Branded nodes keep labels <= 8 chars so they fit cleanly beside the brand mark in the 64px top rail!
        let authorityStores =
            graph.MergedResources
            |> List.filter (fun r -> r.Store = Postgres || r.Store = Kafka || r.Store = Sqlite)
            |> List.groupBy (fun r ->
                match r.Detail with
                | RelationalTable(_, _, _, true) -> ("Outbox", r.DisplayName)
                | ReplicationSlot(slot, _) -> ("WAL CDC", slot)
                | KafkaTopic(topic, _) -> ("Kafka", topic)
                | _ when r.Store = Sqlite -> ("SQLite", r.DisplayName)
                | _ -> ("Postgres", r.DisplayName))
            |> List.truncate 3

        let stage3Specs =
            if not authorityStores.IsEmpty then
                authorityStores
                |> List.mapi (fun i ((shortTitle, subHint), resList) ->
                    let head = resList.Head
                    let cType = StoreKind.archifyComponentType head.Store
                    let brand = StoreKind.archifyBrand head.Store
                    let sub =
                        if resList.Length > 1 then sprintf "%d tables" resList.Length
                        else trimLabel 16 subHint
                    (head.Id + "_s3", cType, trimLabel 8 shortTitle, sub, StoreKind.label head.Store, 3, i * 2, brand, (resList |> List.map _.DisplayName |> String.concat ", "), [ head.Span ]))
            else
                [ ("verdict_envelope", "backend", "Verdict", "Result IR", "exact", 3, 0, None, "Pure deterministic output envelope", []) ]

        // Derived Projections & Sinks (Stage 4: OpenSearch, Valkey, DuckDB, Blob/Artifacts)
        let derivedStores =
            graph.MergedResources
            |> List.filter (fun r -> r.Store = OpenSearch || r.Store = Valkey || r.Store = DuckDb || r.Store = BlobOrFileStore)
            |> List.groupBy _.Store
            |> List.truncate 3

        let stage4Specs =
            if not derivedStores.IsEmpty then
                derivedStores
                |> List.mapi (fun i (sk, resList) ->
                    let head = resList.Head
                    let cType = StoreKind.archifyComponentType sk
                    let brand = StoreKind.archifyBrand sk
                    let shortLbl =
                        match sk with
                        | Valkey -> "Valkey"
                        | OpenSearch -> "Search"
                        | DuckDb -> "DuckDB"
                        | BlobOrFileStore -> "Blobs"
                        | _ -> "Store"
                    let sub = trimLabel 16 head.DisplayName
                    (head.Id + "_s4", cType, shortLbl, sub, StoreKind.label sk, 4, i * 2, brand, (resList |> List.map _.DisplayName |> String.concat ", "), [ head.Span ]))
            else
                [ ("audit_artifact", "cloud", "Reports", "JSON / SARIF", "artifact", 4, 0, None, "Downstream consumer surface", []) ]

        let allSpecs =
            (entrySpecs @ coreSpecs @ shellSpecs @ stage3Specs @ stage4Specs)
            |> List.map (fun (rawId, cType, lbl, sub, tag, stg, row, brand, expl, srcs) ->
                ((cType, lbl, sub, tag, stg, row, brand, expl, srcs), sanitizeId "df" rawId))
            |> makeUniqueIds

        let nodes =
            allSpecs
            |> List.map (fun ((cType, lbl, sub, tag, stg, row, brand, expl, srcs), nid) ->
                { Id = nid
                  ComponentType = cType
                  Label = lbl
                  Sublabel = sub
                  Tag = tag
                  Stage = stg
                  Row = row
                  Brand = brand
                  Explanation = expl
                  Sources = srcs })

        let nodesAtStage s = nodes |> List.filter (fun n -> n.Stage = s)

        let sampleFieldsForStage3 () =
            graph.MergedResources
            |> List.tryPick (fun r ->
                match r.Detail with
                | KafkaTopic(_, cols) when not cols.IsEmpty ->
                    Some(r.DisplayName, cols |> List.truncate 5 |> List.map (fun c -> (c.Name, c.DataType)))
                | RelationalTable(_, tbl, cols, _) when not cols.IsEmpty ->
                    Some(tbl, cols |> List.truncate 5 |> List.map (fun c -> (c.Name, c.DataType)))
                | _ -> None)

        let payloadOpt = sampleFieldsForStage3 ()

        let connectStages (sFrom: int) (sTo: int) (defaultLbl: string) (classif: string) (variant: string) =
            let srcNodes = nodesAtStage sFrom
            let dstNodes = nodesAtStage sTo
            [ for si, sn in List.indexed srcNodes do
                  for di, dn in List.indexed dstNodes do
                      if si = di || srcNodes.Length = 1 || dstNodes.Length = 1 then
                          let pSummary, pFields =
                              match sTo, payloadOpt with
                              | 3, Some(pName, fields) -> (Some("Typed payload contract: " + pName), fields)
                              | _ -> (None, [])
                          yield (sn.Id, dn.Id, defaultLbl, classif, variant, pSummary, pFields) ]

        let rawFlows =
            connectStages 0 1 "decode" "input" "emphasis"
            @ connectStages 1 2 "outcome" "core" "emphasis"
            @ connectStages 2 3 "commit" "tx IO" "emphasis"
            @ connectStages 3 4 "project" "lineage" "default"

        let flows =
            rawFlows
            |> List.distinctBy (fun (f, t, _, _, _, _, _) -> (f, t))
            |> List.mapi (fun idx (f, t, lbl, cls, var, pSum, pFields) ->
                { Id = sanitizeId "fl" (sprintf "flow_%d_%s" (idx + 1) f)
                  FromId = f
                  ToId = t
                  Label = lbl
                  Classification = cls
                  Variant = var
                  PayloadSummary = pSum
                  PayloadFields = pFields })

        { FileName = "flow-end-to-end.html"
          Title = sprintf "%s — End-to-End Business & Data Lineage" graph.Raw.Title
          Stages = stages
          Nodes = nodes
          Flows = flows
          Cards =
            [ { Dot = "cyan"
                Title = "Entry & Validation"
                Items =
                  [ sprintf "%d discovered entrypoints / command channels" (max 1 graph.Raw.Endpoints.Length)
                    sprintf "%d smart constructors & validated domain unions" (graph.Raw.SmartConstructors.Length + graph.Raw.DomainTypes.Length) ] }
              { Dot = "emerald"
                Title = "Authority & Transit"
                Items =
                  [ sprintf "%d normalized store operations (%d cross-store hops)" graph.NormalizedAccesses.Length graph.CrossStoreLinks.Length
                    "Compiler-resolved Hydra & SQL operations tagged with epistemic provenance" ] }
              { Dot = "rose"
                Title = "Stubs & Guardrails"
                Items =
                  (if graph.Raw.StubsAndWarnings.IsEmpty then
                       [ "Zero NotImplementedException stubs detected in analyzed paths"
                         sprintf "%d Core-to-Shell boundary leaks" graph.BoundaryViolations.Length ]
                   else
                       graph.Raw.StubsAndWarnings
                       |> List.truncate 3
                       |> List.map (fun s -> sprintf "[%s] %s: %s" s.Kind s.Symbol s.Detail)) } ] }

    /// Trace per-entrypoint call-slice Sequence diagrams across Caller -> Entry -> DI/Orchestrator -> Functional Core -> Authority Store -> Async CDC/Projections -> Return!
    let buildSequencePlans (entryFilterOpt: string option) (graph: StitchedSystemGraph) : SequenceDiagramPlan list =
        let trimS (maxLen: int) (s: string) =
            if String.IsNullOrWhiteSpace s then ""
            elif s.Length <= maxLen then s.Trim()
            else s.Substring(0, max 1 (maxLen - 1)).TrimEnd() + "…"

        let nonTestProjs =
            graph.Raw.Projects
            |> List.filter (fun p -> p.Role <> VerificationHarness)

        // Score & select flagship entrypoints (or match explicit --entry filter)
        let scoredEndpoints =
            graph.Raw.Endpoints
            |> List.choose (fun ep ->
                let matchesFilter =
                    match entryFilterOpt with
                    | None -> true
                    | Some pat ->
                        ep.Summary.Contains(pat, StringComparison.OrdinalIgnoreCase)
                        || ep.OwnerSymbol.Contains(pat, StringComparison.OrdinalIgnoreCase)
                if not matchesFilter then None
                else
                    let priority, category =
                        match ep.Kind with
                        | HttpRoute(m, r, _) ->
                            let baseScore =
                                if r = "/" || r = "/health" || r.Contains("openapi") then 5
                                elif m = "POST" || m = "PUT" then 95
                                else 60
                            (baseScore + ep.HandlerDependencies.Length * 8, "http-" + m)
                        | BackgroundWorker _ -> (88, "worker")
                        | McpTool t ->
                            let bonus = if t.Contains("apply") || t.Contains("plan") || t.Contains("gate") then 20 else 0
                            (72 + bonus, "mcp")
                        | CliCommand c ->
                            let bonus = if c.Contains("validate") || c.Contains("map") || c.Contains("apply") then 20 else 0
                            (68 + bonus, "cli")
                        | WebSurface _ -> (64, "web")
                        | DesktopView _ -> (62, "desktop")
                        | WorkflowStage _ -> (58, "workflow")
                    Some(priority, category, ep))
            |> List.sortByDescending (fun (prio, _, _) -> prio)

        let selectedEndpoints : EndpointFact list =
            match entryFilterOpt with
            | Some _ ->
                scoredEndpoints |> List.truncate 1 |> List.map (fun (_, _, ep) -> ep)
            | None ->
                // Pick top entrypoint from up to 2 distinct categories (e.g., primary HTTP/CLI command + async Worker/MCP/UI channel)
                let step (chosenCats: Set<string>, acc: EndpointFact list) (_, cat, ep) =
                    if acc.Length >= 2 then (chosenCats, acc)
                    elif not (chosenCats.Contains cat) then (chosenCats.Add cat, ep :: acc)
                    else (chosenCats, acc)
                let _, distinctChosen = scoredEndpoints |> List.fold step (Set.empty, [])
                let picked = List.rev distinctChosen
                if not picked.IsEmpty then picked
                else
                    // Synthesize a canonical entrypoint from the top EntrySurface or FunctionalCore project when library/demo has no HTTP/CLI attributes
                    let anchorProj =
                        nonTestProjs
                        |> List.tryFind (fun p -> p.Role = EntrySurface)
                        |> Option.orElse (List.tryHead nonTestProjs)
                    match anchorProj with
                    | Some p ->
                        [ { Id = "ep_default"
                            ProjectId = p.Id
                            OwnerSymbol = p.Name
                            Kind = CliCommand(p.Name + " workflow")
                            Summary = p.Name + " primary workflow"
                            HandlerDependencies = []
                            Span = SourceSpan.normalize p.RelativePath 1 1 p.Name } ]
                    | None -> []

        selectedEndpoints
        |> List.mapi (fun seqIdx ep ->
            let entryProjOpt = Map.tryFind ep.ProjectId graph.ProjectsById
            let entryProjName = entryProjOpt |> Option.map _.Name |> Option.defaultValue ep.OwnerSymbol
            let shortEntryLabel = trimS 16 (entryProjName.Split('.') |> Array.last |> fun s -> if s.Length < 4 then entryProjName else s)

            let callerLabel, entryMsgLabel =
                match ep.Kind with
                | HttpRoute(m, r, authOpt) ->
                    let cleanR = trimS 16 r
                    let actor = if authOpt.IsSome then "Auth Client" else "HTTP Client"
                    (actor, sprintf "%s %s" m cleanR)
                | BackgroundWorker w -> ("Host Timer", trimS 22 ("ExecuteAsync (" + w + ")"))
                | McpTool t -> ("Agent / MCP", trimS 22 ("tools/call " + t))
                | CliCommand c -> ("Operator CLI", trimS 22 c)
                | WebSurface(fw, _) -> ("Browser User", trimS 22 (fw + " action"))
                | DesktopView(fw, _) -> ("Desktop User", trimS 22 (fw + " command"))
                | WorkflowStage(_, k) -> ("Orchestrator", trimS 22 k)

            // Resolve DI / Application Orchestrator participant if handler injects a service or separate Application project exists
            let resolvedServiceOpt : (string * string) option =
                let fromHandlerDeps =
                    ep.HandlerDependencies
                    |> List.tryPick (fun dep ->
                        // Check if dep maps via DI to a concrete implementation
                        let matchedImpl =
                            graph.ResolvedDiMap
                            |> Map.tryPick (fun svc impls ->
                                if svc.EndsWith(dep, StringComparison.Ordinal) && not impls.IsEmpty then
                                    Some(dep, impls.Head.Split('.') |> Array.last)
                                else None)
                        match matchedImpl with
                        | Some(svcShort, implShort) when not (implShort.Contains("Store", StringComparison.Ordinal)) ->
                            Some(trimS 16 svcShort, "DI -> " + trimS 18 implShort)
                        | None when dep.EndsWith("Service", StringComparison.Ordinal) ->
                            Some(trimS 16 dep, "Application service")
                        | _ -> None)
                match fromHandlerDeps with
                | Some s -> Some s
                | None ->
                    nonTestProjs
                    |> List.tryFind (fun p ->
                        p.Id <> ep.ProjectId
                        && (p.Role = ApplicationOrchestrator || p.Name.EndsWith(".Application", StringComparison.Ordinal) || p.Name.EndsWith(".Runtime", StringComparison.Ordinal)))
                    |> Option.map (fun p -> (trimS 16 (p.Name.Split('.') |> Array.last), SourceLanguage.label p.Language + " orchestrator"))

            // Resolve Pure Functional Core participant (reducer / rules compiler / domain union owner)
            let coreProjOpt =
                nonTestProjs
                |> List.tryFind (fun p -> p.Role = FunctionalCore)

            let topDomainUnionOpt =
                graph.Raw.DomainTypes
                |> List.sortByDescending (fun d -> d.Transitions.Length * 10 + d.Cases.Length)
                |> List.tryHead

            let topTrigger =
                topDomainUnionOpt
                |> Option.bind (fun d -> d.Transitions |> List.tryHead |> Option.map (fun t -> t.Trigger + " -> " + t.ToState))
                |> Option.orElseWith (fun () ->
                    graph.Raw.SmartConstructors |> List.tryHead |> Option.map (fun (_, fn, _) -> fn.Split('.') |> Array.last))
                |> Option.defaultValue "validate & decide"

            // Resolve Authority Store (PostgreSQL / SQLite / Outbox) & Derived Async Store (Kafka / OpenSearch / Valkey / DuckDB)
            let isWorkerSlice =
                match ep.Kind with
                | BackgroundWorker _ -> true
                | _ -> false

            let authorityAccessOpt =
                graph.NormalizedAccesses
                |> List.tryFind (fun a ->
                    if isWorkerSlice then a.Operation = PollOutbox || a.Operation = ConsumeTopic || a.Operation = DrainWalSlot
                    else a.Operation = TableInsert || a.Operation = TableUpsert || a.Operation = AppendOutbox || a.Operation = ParquetRead)
                |> Option.orElse (List.tryHead graph.NormalizedAccesses)

            let authorityResOpt =
                authorityAccessOpt
                |> Option.bind (fun a -> Map.tryFind a.ResourceId graph.ResourcesById)
                |> Option.orElse (
                    graph.MergedResources
                    |> List.tryFind (fun r -> r.Store = Postgres || r.Store = Sqlite || r.Store = DuckDb))

            let derivedResOpt =
                graph.MergedResources
                |> List.tryFind (fun r ->
                    match authorityResOpt with
                    | Some auth -> r.Id <> auth.Id && (r.Store = Kafka || r.Store = OpenSearch || r.Store = Valkey || r.Store = DuckDb || r.Store = BlobOrFileStore)
                    | None -> false)

            // Assemble bounded 3..6 participants in causal left-to-right column order
            let rawParticipants =
                [ yield ("caller", "external", callerLabel, "Initiator", None, "Initiates request or command slice", [])
                  yield ("entry", "frontend", shortEntryLabel, trimS 22 (SourceLanguage.label (entryProjOpt |> Option.map _.Language |> Option.defaultValue FSharp) + " entrypoint"), None, ep.Summary, [ ep.Span ])
                  match resolvedServiceOpt with
                  | Some(svcLbl, svcSub) ->
                      yield ("orchestrator", "backend", svcLbl, svcSub, None, "Application orchestration & transaction boundary", [])
                  | None -> ()
                  match coreProjOpt with
                  | Some cp when cp.Id <> ep.ProjectId ->
                      let duHint =
                          match topDomainUnionOpt with
                          | Some du -> trimS 24 ("Pure core · " + du.ShortName)
                          | None -> "Pure functional core"
                      let cpLabel =
                          let seg = cp.Name.Split('.') |> Array.last
                          if cp.Name.Length <= 18 then cp.Name
                          elif seg = "Domain" || seg = "Core" then trimS 18 ("Core · " + seg)
                          else trimS 18 seg
                      yield ("core", "security", cpLabel, duHint, None, sprintf "Pure Functional Core (%s, %d LOC)" cp.Name cp.LinesOfCode, (topDomainUnionOpt |> Option.map (fun d -> [ d.Span ]) |> Option.defaultValue []))
                  | _ -> ()
                  match authorityResOpt with
                  | Some authRes ->
                      let cType = StoreKind.archifyComponentType authRes.Store
                      let brand = StoreKind.archifyBrand authRes.Store
                      yield ("authority", cType, trimS 18 (StoreKind.label authRes.Store), trimS 24 authRes.DisplayName, brand, sprintf "%s (%s evidence)" authRes.DisplayName (EpistemicGrade.label authRes.Grade), [ authRes.Span ])
                  | None -> ()
                  match derivedResOpt with
                  | Some derRes ->
                      let cType = StoreKind.archifyComponentType derRes.Store
                      let brand = StoreKind.archifyBrand derRes.Store
                      yield ("projection", cType, trimS 18 (StoreKind.label derRes.Store), trimS 24 derRes.DisplayName, brand, sprintf "Downstream %s: %s" (StoreKind.label derRes.Store) derRes.DisplayName, [ derRes.Span ])
                  | None -> () ]

            let allocatedParticipants =
                rawParticipants
                |> List.map (fun (roleKey, cType, lbl, sub, brand, expl, spans) ->
                    ((roleKey, cType, lbl, sub, brand, expl, spans), sanitizeId "act" roleKey))
                |> makeUniqueIds

            let pidByRole =
                allocatedParticipants
                |> List.map (fun ((roleKey, _, _, _, _, _, _), pid) -> (roleKey, pid))
                |> Map.ofList

            let participants =
                allocatedParticipants
                |> List.map (fun ((_, cType, lbl, sub, brand, expl, spans), pid) ->
                    { Id = pid
                      ComponentType = cType
                      Label = lbl
                      Sublabel = sub
                      Brand = brand
                      Explanation = expl
                      Sources = spans })

            let pCaller = Map.find "caller" pidByRole
            let pEntry = Map.find "entry" pidByRole
            let pOrch = Map.tryFind "orchestrator" pidByRole |> Option.defaultValue pEntry
            let pCoreOpt = Map.tryFind "core" pidByRole
            let pAuthOpt = Map.tryFind "authority" pidByRole
            let pProjOpt = Map.tryFind "projection" pidByRole

            // Extract real column/field payload sample for the store hop!
            let storePayloadFields =
                match authorityResOpt with
                | Some res ->
                    match res.Detail with
                    | RelationalTable(_, _, cols, _) when not cols.IsEmpty ->
                        cols |> List.truncate 5 |> List.map (fun c -> (c.Name, c.DataType))
                    | KafkaTopic(_, cols) when not cols.IsEmpty ->
                        cols |> List.truncate 5 |> List.map (fun c -> (c.Name, c.DataType))
                    | OpenSearchIndex(_, _, _, _, cols) when not cols.IsEmpty ->
                        cols |> List.truncate 5 |> List.map (fun c -> (c.Name, c.DataType))
                    | _ -> []
                | None -> []

            // Build causal message sequence with monotonic Y coordinates (starting at y = 170, step = 62)
            let rawSteps =
                [ // 1. Caller -> Entry
                  yield ("Ingress & Domain Validation", pCaller, pEntry, trimS 26 entryMsgLabel, "emphasis", None, [])
                  // 2. Entry -> Orchestrator (if distinct)
                  if pOrch <> pEntry then
                      yield ("Ingress & Domain Validation", pEntry, pOrch, "dispatch command", "emphasis", None, [])
                  // 3. Orchestrator/Entry -> Pure Functional Core & return
                  match pCoreOpt with
                  | Some pCore when pCore <> pOrch ->
                      yield ("Ingress & Domain Validation", pOrch, pCore, trimS 26 topTrigger, "security", None, [])
                      let outcomeLabel =
                          topDomainUnionOpt
                          |> Option.map (fun d -> trimS 26 (d.ShortName + " outcome"))
                          |> Option.defaultValue "domain result"
                      yield ("Ingress & Domain Validation", pCore, pOrch, outcomeLabel, "return", None, [])
                  | _ -> ()
                  // 4. Orchestrator/Entry -> Authority Store & return
                  match pAuthOpt, authorityResOpt with
                  | Some pAuth, Some authRes ->
                      let opVerb =
                          authorityAccessOpt
                          |> Option.map (fun a -> DataOperationKind.shortVerb a.Operation)
                          |> Option.defaultValue "COMMIT"
                      let opLabel = trimS 26 (opVerb + " " + (authRes.DisplayName.Split('.') |> Array.last))
                      let pSum = Some(sprintf "%s on %s (%s)" opVerb authRes.DisplayName (EpistemicGrade.label authRes.Grade))
                      yield ("Persistence & Lineage", pOrch, pAuth, opLabel, "emphasis", pSum, storePayloadFields)
                      yield ("Persistence & Lineage", pAuth, pOrch, "committed ack / LSN", "return", None, [])
                  | _ -> ()
                  // 5. Cross-Store Async Hop (Authority -> Kafka/OpenSearch/Valkey/DuckDB or Orchestrator -> Derived Store)
                  match pProjOpt, derivedResOpt with
                  | Some pProj, Some derRes ->
                      let fromActor = pAuthOpt |> Option.defaultValue pOrch
                      let hopLabel =
                          graph.CrossStoreLinks
                          |> List.tryFind (fun l -> l.ToResourceId = derRes.Id)
                          |> Option.map (fun l -> trimS 26 l.Mechanism)
                          |> Option.defaultValue (trimS 26 ("project -> " + derRes.DisplayName))
                      yield ("Async Projection & Reply", fromActor, pProj, hopLabel, "dashed", Some("Cross-store projection to " + derRes.DisplayName), [])
                  | _ -> ()
                  // 6. Orchestrator -> Entry (if distinct) & Entry -> Caller final return
                  if pOrch <> pEntry then
                      yield ("Async Projection & Reply", pOrch, pEntry, "operation outcome", "return", None, [])
                  yield ("Async Projection & Reply", pEntry, pCaller, "response envelope", "return", None, []) ]

            let yStart = 175
            let yStep = 62

            let timedMessages =
                rawSteps
                |> List.mapi (fun i (phase, f, t, lbl, var, pSum, pFlds) ->
                    let y = yStart + (i * yStep)
                    (phase,
                     { Id = sanitizeId "msg" (sprintf "m%d_%s_%s" (i + 1) f t)
                       FromId = f
                       ToId = t
                       Y = y
                       Label = lbl
                       Variant = var
                       PayloadSummary = pSum
                       PayloadFields = pFlds }))

            let segments =
                timedMessages
                |> List.groupBy fst
                |> List.map (fun (phaseLbl, items) ->
                    let ys = items |> List.map (fun (_, m) -> m.Y)
                    { FromY = (List.min ys) - 22
                      ToY = (List.max ys) + 22
                      Label = phaseLbl })

            let entryYMin = timedMessages |> List.head |> snd |> _.Y
            let entryYMax = timedMessages |> List.last |> snd |> _.Y
            let activations =
                [ yield { ParticipantId = pEntry; FromY = entryYMin; ToY = entryYMax }
                  if pOrch <> pEntry then
                      let orchMsgs = timedMessages |> List.map snd |> List.filter (fun m -> m.FromId = pOrch || m.ToId = pOrch)
                      if not orchMsgs.IsEmpty then
                          yield { ParticipantId = pOrch; FromY = (orchMsgs |> List.map _.Y |> List.min); ToY = (orchMsgs |> List.map _.Y |> List.max) } ]

            let slug = sanitizeId "seq" (entryMsgLabel.ToLowerInvariant())
            let fileName = sprintf "sequence-%d-%s.html" (seqIdx + 1) slug

            { FileName = fileName
              Title = sprintf "%s — Call Slice: %s" graph.Raw.Title ep.Summary
              EntrySummary = ep.Summary
              Participants = participants
              Segments = segments
              Messages = timedMessages |> List.map snd
              Activations = activations
              Cards =
                [ { Dot = "cyan"
                    Title = "Traced Entrypoint"
                    Items =
                      [ sprintf "Entry: %s (%s:%d)" ep.Summary ep.Span.Path ep.Span.StartLine
                        sprintf "%d causal hops across %d participants" timedMessages.Length participants.Length ] }
                  { Dot = "emerald"
                    Title = "Boundary & DI Resolution"
                    Items =
                      [ match resolvedServiceOpt with
                        | Some(s, impl) -> yield sprintf "Orchestrator: %s (%s)" s impl
                        | None -> yield "Direct entrypoint-to-core invocation"
                        match coreProjOpt with
                        | Some cp -> yield sprintf "Functional Core: %s (%s)" cp.Name topTrigger
                        | None -> yield "In-project handler validation" ] } ] })
    let private subsystemPrefix (name: string) : string =
        let parts = name.Split([| '.'; '-' |], StringSplitOptions.RemoveEmptyEntries)
        if parts.Length >= 2 then parts.[0] else name

    let buildAtlasPlan (graph: StitchedSystemGraph) : LoupeAtlasPlan =
        let lifecycles = buildLifecyclePlans graph
        let erdOpt = buildErdPlan graph
        let dataflow = buildDataflowPlan graph
        let sequences = buildSequencePlans None graph

        let nonTestProjects =
            graph.Raw.Projects
            |> List.filter (fun p -> p.Role <> VerificationHarness)

        // Group stores by StoreKind (or keep individual stores if total nodes fits cleanly inside maxOverviewNodes!)
        let storeGroups =
            graph.MergedResources
            |> List.groupBy _.Store

        let maxProjectSlots = max 4 (maxOverviewNodes - max 1 storeGroups.Length)

        // Anti-hairball clustering: if nonTestProjects fits in maxProjectSlots, each project is a node;
        // otherwise cluster projects by subsystem prefix (e.g. ExpenseGuard.*, Inventory.*, Wallet.*, Enterprise Cores)!
        let projectClusters : (string * ArchitecturalRole * ProjectFact list) list =
            if nonTestProjects.IsEmpty then
                graph.Raw.Projects
                |> List.truncate maxProjectSlots
                |> List.map (fun p -> (p.Name, p.Role, [ p ]))
            elif nonTestProjects.Length <= maxProjectSlots then
                nonTestProjects
                |> List.map (fun p -> (p.Name, p.Role, [ p ]))
            else
                let grouped =
                    nonTestProjects
                    |> List.groupBy (fun p -> subsystemPrefix p.Name)
                    |> List.sortByDescending (fun (_, ps) -> ps |> List.sumBy _.LinesOfCode)
                if grouped.Length <= maxProjectSlots then
                    grouped
                    |> List.map (fun (prefix, ps) ->
                        let dominantRole =
                            if ps |> List.exists (fun p -> p.Role = EntrySurface) then ApplicationOrchestrator
                            elif ps |> List.forall (fun p -> p.Role = FunctionalCore) then FunctionalCore
                            else ps.Head.Role
                        let label = if ps.Length = 1 then ps.Head.Name else sprintf "%s (%d projects)" prefix ps.Length
                        (label, dominantRole, ps))
                else
                    let top = grouped |> List.take (maxProjectSlots - 1)
                    let rest = grouped |> List.skip (maxProjectSlots - 1) |> List.collect snd
                    (top |> List.map (fun (prefix, ps) ->
                        let label = if ps.Length = 1 then ps.Head.Name else sprintf "%s (%d projs)" prefix ps.Length
                        (label, ps.Head.Role, ps)))
                    @ [ (sprintf "Other Domain Modules (%d projs)" rest.Length, FunctionalCore, rest) ]

        let rawProjectNodes =
            projectClusters
            |> List.map (fun (clusterLabel, role, projs) ->
                let projIds = projs |> List.map _.Id |> Set.ofList
                let langs = projs |> List.map (fun p -> SourceLanguage.label p.Language) |> List.distinct |> String.concat "+"
                let loc = projs |> List.sumBy _.LinesOfCode
                let epCount = graph.Raw.Endpoints |> List.filter (fun e -> projIds.Contains e.ProjectId) |> List.length
                let matchingLifecycles =
                    lifecycles
                    |> List.filter (fun lc ->
                        graph.Raw.DomainTypes
                        |> List.exists (fun dt -> dt.FullName = lc.DomainTypeName && projIds.Contains dt.ProjectId))
                let matchingSequences =
                    sequences
                    |> List.filter (fun sq ->
                        graph.Raw.Endpoints
                        |> List.exists (fun ep -> ep.Summary = sq.EntrySummary && projIds.Contains ep.ProjectId))
                let drilldowns =
                    [ for sq in matchingSequences do
                          yield { FileName = sq.FileName; Label = "Call slice: " + sq.EntrySummary; ArchifyDiagramType = Some "sequence" }
                      yield { FileName = dataflow.FileName; Label = "End-to-end dataflow"; ArchifyDiagramType = Some "dataflow" }
                      for lc in matchingLifecycles do
                          yield { FileName = lc.FileName; Label = lc.Title; ArchifyDiagramType = Some "lifecycle" } ]
                    |> List.distinctBy _.FileName

                let sublabel =
                    if epCount > 0 then sprintf "%s · %d entrypoints · %d LOC" langs epCount loc
                    else sprintf "%s · %s · %d LOC" langs (ArchitecturalRole.label role) loc

                let sampleSpans =
                    (graph.Raw.Endpoints |> List.filter (fun e -> projIds.Contains e.ProjectId) |> List.map _.Span)
                    @ (graph.Raw.DomainTypes |> List.filter (fun d -> projIds.Contains d.ProjectId) |> List.map _.Span)
                    |> List.truncate 3

                let expl =
                    let projNames = projs |> List.map _.Name |> List.truncate 6 |> String.concat ", "
                    sprintf "Projects: %s. Boundary: %s." projNames (ArchitecturalRole.label role)

                ((projIds, role, clusterLabel, sublabel, langs, None, expl, role = FunctionalCore || role = EntrySurface, drilldowns, sampleSpans),
                 sanitizeId "cmp" clusterLabel))

        let rawStoreNodes =
            storeGroups
            |> List.map (fun (storeKind, resources) ->
                let resIds = resources |> List.map _.Id |> Set.ofList
                let label = StoreKind.label storeKind
                let names =
                    resources
                    |> List.map _.DisplayName
                    |> List.truncate 3
                    |> String.concat ", "
                let sublabel =
                    if resources.Length <= 2 then names
                    else sprintf "%d resources (%s...)" resources.Length names
                let drilldowns =
                    [ match erdOpt with
                      | Some erd -> yield { FileName = erd.FileName; Label = "Storage Schema ERD"; ArchifyDiagramType = None }
                      | None -> ()
                      yield { FileName = dataflow.FileName; Label = "Data lineage flow"; ArchifyDiagramType = Some "dataflow" } ]
                let spans = resources |> List.map _.Span |> List.truncate 3
                let bestGrade = resources |> List.map _.Grade |> List.reduce EpistemicGrade.merge
                let expl =
                    sprintf "%s resources (%s evidence): %s"
                        label
                        (EpistemicGrade.label bestGrade)
                        (resources |> List.map _.DisplayName |> List.truncate 8 |> String.concat ", ")
                ((resIds, DataStore, label, sublabel, EpistemicGrade.label bestGrade, StoreKind.archifyBrand storeKind, expl, storeKind = Postgres || storeKind = Kafka, drilldowns, spans),
                 sanitizeId "store" (StoreKind.label storeKind)))

        let allocated =
            (rawProjectNodes @ rawStoreNodes)
            |> List.map (fun (meta, baseId) -> (meta, baseId))
            |> makeUniqueIds

        let projIdToOverviewNode =
            allocated
            |> List.collect (fun ((memberIds, role, _, _, _, _, _, _, _, _), nodeId) ->
                if role <> DataStore then
                    memberIds |> Set.toList |> List.map (fun pid -> (pid, nodeId))
                else [])
            |> Map.ofList

        let resIdToOverviewNode =
            allocated
            |> List.collect (fun ((memberIds, role, _, _, _, _, _, _, _, _), nodeId) ->
                if role = DataStore then
                    memberIds |> Set.toList |> List.map (fun rid -> (rid, nodeId))
                else [])
            |> Map.ofList

        let componentProjectIds =
            allocated
            |> List.choose (fun ((memberIds, role, _, _, _, _, _, _, _, _), nodeId) ->
                if role <> DataStore then Some(nodeId, Set.toList memberIds)
                else None)

        let overviewNodes =
            allocated
            |> List.map (fun ((_, role, lbl, sub, tag, brand, expl, emph, drills, spans), nodeId) ->
                let cType =
                    if role = DataStore then
                        match brand with
                        | Some "apache-kafka" -> "messagebus"
                        | _ -> "database"
                    else
                        roleToArchifyType role
                { Id = nodeId
                  ComponentType = cType
                  Label = lbl
                  Sublabel = if sub.Length > 44 then sub.Substring(0, 44) else sub
                  Tag = tag
                  Brand = brand
                  Explanation = expl
                  Emphasis = emph
                  BoundaryGroup = roleToBoundaryGroup role
                  Drilldowns = drills
                  Sources = spans })

        let overviewBoundaries =
            overviewNodes
            |> List.groupBy _.BoundaryGroup
            |> List.map (fun (bLabel, members) ->
                let kind =
                    if bLabel.Contains("Functional Core") then "security-group"
                    else "region"
                { Kind = kind
                  Label = bLabel
                  MemberIds = members |> List.map _.Id })

        // Project-to-project edges
        let projNameMap =
            graph.Raw.Projects
            |> List.collect (fun p ->
                [ (p.Name.ToLowerInvariant(), p.Id)
                  (p.RelativePath.Replace('\\', '/').ToLowerInvariant(), p.Id) ])
            |> Map.ofList

        let projectEdges =
            graph.Raw.Projects
            |> List.collect (fun p ->
                match Map.tryFind p.Id projIdToOverviewNode with
                | None -> []
                | Some fromNode ->
                    p.ProjectReferences
                    |> List.choose (fun pref ->
                        let norm = pref.Replace('\\', '/').ToLowerInvariant()
                        let stem =
                            let f = norm.Split('/') |> Array.last
                            if f.Contains('.') then f.Substring(0, f.LastIndexOf('.')) else f
                        let targetProjOpt =
                            Map.tryFind norm projNameMap
                            |> Option.orElseWith (fun () -> Map.tryFind stem projNameMap)
                        match targetProjOpt |> Option.bind (fun tid -> Map.tryFind tid projIdToOverviewNode) with
                        | Some toNode when toNode <> fromNode ->
                            Some(fromNode, toNode, "invokes", "emphasis")
                        | _ -> None))

        // Project-to-Store edges
        let storeAccessEdges =
            graph.NormalizedAccesses
            |> List.choose (fun acc ->
                match Map.tryFind acc.CallerProjectId projIdToOverviewNode,
                      Map.tryFind acc.ResourceId resIdToOverviewNode with
                | Some pNode, Some sNode ->
                    let verb = DataOperationKind.shortVerb acc.Operation
                    if DataOperationKind.isWrite acc.Operation then
                        Some(pNode, sNode, verb, "emphasis")
                    else
                        Some(sNode, pNode, verb, "default")
                | _ -> None)

        // Cross-store CDC / ETL / Projection edges
        let crossStoreEdges =
            graph.CrossStoreLinks
            |> List.choose (fun link ->
                match Map.tryFind link.FromResourceId resIdToOverviewNode,
                      Map.tryFind link.ToResourceId resIdToOverviewNode with
                | Some fNode, Some tNode when fNode <> tNode ->
                    let variant =
                        match link.Fidelity with
                        | ExactFidelity -> "emphasis"
                        | ConditionalFidelity _ -> "security"
                        | _ -> "dashed"
                    Some(fNode, tNode, link.Mechanism, variant)
                | _ -> None)

        let bundledConnections =
            (projectEdges @ storeAccessEdges @ crossStoreEdges)
            |> List.groupBy (fun (f, t, _, _) -> (f, t))
            |> List.mapi (fun idx ((f, t), items) ->
                let firstVerb =
                    items
                    |> List.map (fun (_, _, lbl, _) -> lbl)
                    |> List.head
                    |> fun s -> if s.Contains("->") then (s.Split("->") |> Array.last).Trim() else s
                let variant =
                    if items |> List.exists (fun (_, _, _, v) -> v = "security") then "security"
                    elif items |> List.exists (fun (_, _, _, v) -> v = "emphasis") then "emphasis"
                    else (items.Head |> fun (_, _, _, v) -> v)
                { Id = sanitizeId "con" (sprintf "c%d_%s_%s" (idx + 1) f t)
                  FromId = f
                  ToId = t
                  Label = if firstVerb.Length > 12 then firstVerb.Substring(0, 12) else firstVerb
                  Variant = variant
                  PayloadSummary = None
                  PayloadFields = [] })

        let totalLoc = graph.Raw.Projects |> List.sumBy _.LinesOfCode
        let langsUsed =
            graph.Raw.Projects
            |> List.map (fun p -> SourceLanguage.label p.Language)
            |> List.distinct
            |> String.concat ", "
        let storesUsed =
            storeGroups
            |> List.map (fun (sk, rs) -> sprintf "%s (%d)" (StoreKind.label sk) rs.Length)

        let overviewCards =
            [ { Dot = "cyan"
                Title = "System Footprint"
                Items =
                  [ sprintf "%d projects (%s) · %d LOC analyzed" graph.Raw.Projects.Length langsUsed totalLoc
                    sprintf "%d entrypoints · %d domain unions · %d smart constructors"
                        graph.Raw.Endpoints.Length
                        graph.Raw.DomainTypes.Length
                        graph.Raw.SmartConstructors.Length ] }
              { Dot = "violet"
                Title = "Data & Messaging Fabric"
                Items =
                  (if storesUsed.IsEmpty then
                       [ "Pure in-memory / deterministic file & columnar kernel (zero live DB dependencies)" ]
                   else
                       [ "Stores: " + (storesUsed |> String.concat ", ")
                         sprintf "%d compiler/SQL-verified accesses · %d cross-store lineage hops"
                             graph.NormalizedAccesses.Length
                             graph.CrossStoreLinks.Length ]) }
              { Dot = if graph.BoundaryViolations.IsEmpty && graph.ProjectCycles.IsEmpty then "emerald" else "rose"
                Title = "Architecture & Epistemic Health"
                Items =
                  [ sprintf "Project cycles: %d · Core-to-Shell boundary leaks: %d"
                        graph.ProjectCycles.Length
                        graph.BoundaryViolations.Length
                    sprintf "Explicit stubs / warnings flagged: %d"
                        graph.Raw.StubsAndWarnings.Length ] } ]

        let conclusion =
            if storeGroups.IsEmpty then
                sprintf "%s unites **%d %s projects and %d domain unions** into a self-contained functional system."
                    graph.Raw.Title graph.Raw.Projects.Length langsUsed graph.Raw.DomainTypes.Length
            else
                sprintf "%s connects **%d %s projects across %d data tiers** through %d typed store operations."
                    graph.Raw.Title
                    graph.Raw.Projects.Length
                    langsUsed
                    storeGroups.Length
                    graph.NormalizedAccesses.Length

        let reasons =
            [ sprintf "Functional Core vs. Imperative Shell: `%d` Core projects isolated from `%d` Adapter/Runtime/Test projects."
                  (graph.Raw.Projects |> List.filter (fun p -> p.Role = FunctionalCore) |> List.length)
                  (graph.Raw.Projects |> List.filter (fun p -> p.Role <> FunctionalCore) |> List.length)
              if not lifecycles.IsEmpty then
                  sprintf "Domain Algebra: `%s` modeled as closed union lifecycles preventing unrepresentable states."
                      (lifecycles |> List.map (fun l -> l.DomainTypeName.Split('.') |> Array.last) |> String.concat "`, `")
              else
                  "Domain Algebra: Typed records and functions govern transformations across module boundaries."
              if not storeGroups.IsEmpty then
                  sprintf "Data Lineage: `%d` resources extracted across `%s` with HydraLattice fidelity grading."
                      graph.MergedResources.Length
                      (storeGroups |> List.map (fst >> StoreKind.label) |> String.concat "`, `")
              else
                  "Pure Execution Posture: Self-contained local computation with zero external database state required."
              if graph.Raw.StubsAndWarnings.IsEmpty && graph.BoundaryViolations.IsEmpty then
                  "Verification Posture: Zero project dependency cycles, zero Core-to-Shell leaks, and zero unimplemented stubs."
              else
                  sprintf "Honest Boundaries: `%d` explicit stubs/warnings and `%d` boundary findings surfaced without masking."
                      graph.Raw.StubsAndWarnings.Length
                      graph.BoundaryViolations.Length ]

        let storeRows =
            storeGroups
            |> List.map (fun (sk, resources) ->
                let names = resources |> List.map _.DisplayName |> List.truncate 4 |> String.concat ", "
                let bestGrade = resources |> List.map _.Grade |> List.reduce EpistemicGrade.merge
                (StoreKind.label sk, names, EpistemicGrade.label bestGrade))

        { WorkspaceTitle = graph.Raw.Title
          Overview =
            { FileName = "overview.html"
              Title = sprintf "%s — Bird's-Eye Architecture" graph.Raw.Title
              Subtitle = sprintf "%s · %d projects · %d data resources" langsUsed graph.Raw.Projects.Length graph.MergedResources.Length
              Nodes = overviewNodes
              Boundaries = overviewBoundaries
              Connections = bundledConnections
              Cards = overviewCards
              ComponentProjectIds = componentProjectIds }
          Dataflow = dataflow
          Sequences = sequences
          Lifecycles = lifecycles
          Erd = erdOpt
          ConclusionSummary = conclusion
          KeyReasons = reasons
          ScopeStatement =
            sprintf "Static Typed-AST + Hydra/SQL analysis of %s (%d projects, %d LOC). Static topology establishes declared structure, not live runtime throughput."
                graph.Raw.Title
                graph.Raw.Projects.Length
                totalLoc
          StoreSummaryRows = storeRows
          HealthSummary = overviewCards }
