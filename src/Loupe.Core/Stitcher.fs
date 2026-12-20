namespace Loupe.Core

open System

type CrossStoreLink =
    { FromResourceId: string
      ToResourceId: string
      ViaProjectId: string
      ViaSymbol: string
      Mechanism: string
      Fidelity: CrossStoreFidelity
      Grade: EpistemicGrade }

type BoundaryViolation =
    { ProjectId: string
      ProjectName: string
      CallerSymbol: string
      ForbiddenTarget: string
      Reason: string
      Span: SourceSpan }

type ModuleMetric =
    { Id: string
      Name: string
      ProjectId: string
      Role: ArchitecturalRole
      FanIn: int
      FanOut: int
      Instability: float }

type StitchedSystemGraph =
    { Raw: WorkspaceFacts
      ProjectsById: Map<string, ProjectFact>
      MergedResources: DataResourceFact list
      ResourcesById: Map<string, DataResourceFact>
      NormalizedAccesses: DataAccessFact list
      CrossStoreLinks: CrossStoreLink list
      ResolvedDiMap: Map<string, string list>
      BoundaryViolations: BoundaryViolation list
      ProjectCycles: string list list
      ModuleMetrics: ModuleMetric list }

/// Pure cross-language, DI, and 5-store data lineage stitcher + HydraLattice Symphony fidelity classifier.
module Stitcher =

    let private canonicalResourceKey (res: DataResourceFact) : string =
        match res.Detail with
        | RelationalTable(schema, table, _, _) ->
            sprintf "table:%s:%s.%s" (StoreKind.label res.Store) (schema.ToLowerInvariant()) (table.ToLowerInvariant())
        | ReplicationSlot(slot, _) ->
            sprintf "slot:%s" (slot.ToLowerInvariant())
        | ValkeyKeyspace(prefix, _, _) ->
            sprintf "valkey:%s" (prefix.ToLowerInvariant())
        | OpenSearchIndex(idx, _, _, _, _) ->
            sprintf "opensearch:%s" (idx.ToLowerInvariant())
        | KafkaTopic(topic, _) ->
            sprintf "kafka:%s" (topic.ToLowerInvariant())
        | DuckDbDataset(ds, _, _) ->
            sprintf "duckdb:%s" (ds.ToLowerInvariant())
        | ArtifactBucket(name, _) ->
            sprintf "blob:%s" (name.ToLowerInvariant())

    let private mergeColumnLists (colsA: ColumnSchema list) (colsB: ColumnSchema list) : ColumnSchema list =
        let chooseKeyRole r1 r2 =
            match r1, r2 with
            | PrimaryAndForeignKey x, _ | _, PrimaryAndForeignKey x -> PrimaryAndForeignKey x
            | PrimaryKey, ForeignKey x | ForeignKey x, PrimaryKey -> PrimaryAndForeignKey x
            | PrimaryKey, _ | _, PrimaryKey -> PrimaryKey
            | ForeignKey x, _ | _, ForeignKey x -> ForeignKey x
            | UniqueKey, _ | _, UniqueKey -> UniqueKey
            | OrdinaryColumn, OrdinaryColumn -> OrdinaryColumn

        let combined = colsA @ colsB
        combined
        |> List.groupBy (fun c -> c.Name.ToLowerInvariant())
        |> List.map (fun (_, group) ->
            group
            |> List.reduce (fun a b ->
                { Name = a.Name
                  DataType = if a.DataType = "unknown" || String.IsNullOrWhiteSpace a.DataType then b.DataType else a.DataType
                  IsNullable = a.IsNullable && b.IsNullable
                  KeyRole = chooseKeyRole a.KeyRole b.KeyRole
                  CheckConstraint =
                    match a.CheckConstraint, b.CheckConstraint with
                    | Some c, _ -> Some c
                    | None, Some c -> Some c
                    | None, None -> None }))

    let private mergeResourceGroup (items: DataResourceFact list) : DataResourceFact * string list =
        let sorted = items |> List.sortByDescending (fun r -> EpistemicGrade.rank r.Grade)
        let primary = sorted.Head
        let allIds = items |> List.map _.Id |> List.distinct
        let mergedGrade = items |> List.map _.Grade |> List.reduce EpistemicGrade.merge
        let mergedDetail =
            match primary.Detail with
            | RelationalTable(s, t, _, isOutbox) ->
                let allCols =
                    items
                    |> List.collect (fun r ->
                        match r.Detail with
                        | RelationalTable(_, _, cols, _) -> cols
                        | _ -> [])
                let anyOutbox =
                    isOutbox
                    || (items |> List.exists (fun r ->
                        match r.Detail with
                        | RelationalTable(_, _, _, o) -> o
                        | _ -> false))
                RelationalTable(s, t, mergeColumnLists allCols [], anyOutbox)
            | OpenSearchIndex(idx, nested, joinRel, aliasT, _) ->
                let allFields =
                    items
                    |> List.collect (fun r ->
                        match r.Detail with
                        | OpenSearchIndex(_, _, _, _, f) -> f
                        | _ -> [])
                let anyNested =
                    nested
                    || (items |> List.exists (fun r ->
                        match r.Detail with
                        | OpenSearchIndex(_, n, _, _, _) -> n
                        | _ -> false))
                let mergedJoin =
                    items
                    |> List.tryPick (fun r ->
                        match r.Detail with
                        | OpenSearchIndex(_, _, Some j, _, _) -> Some j
                        | _ -> None)
                    |> Option.orElse joinRel
                let mergedAlias =
                    items
                    |> List.tryPick (fun r ->
                        match r.Detail with
                        | OpenSearchIndex(_, _, _, Some a, _) -> Some a
                        | _ -> None)
                    |> Option.orElse aliasT
                OpenSearchIndex(idx, anyNested, mergedJoin, mergedAlias, mergeColumnLists allFields [])
            | KafkaTopic(topic, _) ->
                let allFields =
                    items
                    |> List.collect (fun r ->
                        match r.Detail with
                        | KafkaTopic(_, f) -> f
                        | _ -> [])
                KafkaTopic(topic, mergeColumnLists allFields [])
            | DuckDbDataset(ds, fmt, _) ->
                let allCols =
                    items
                    |> List.collect (fun r ->
                        match r.Detail with
                        | DuckDbDataset(_, _, c) -> c
                        | _ -> [])
                DuckDbDataset(ds, fmt, mergeColumnLists allCols [])
            | other -> other

        ({ primary with Grade = mergedGrade; Detail = mergedDetail }, allIds)

    /// HydraLattice Symphony-inspired cross-store fidelity evaluation.
    let classifyCrossStoreFidelity (source: DataResourceFact) (target: DataResourceFact) : CrossStoreFidelity =
        match source.Store, target.Store, source.Detail, target.Detail with
        | Postgres, Kafka, RelationalTable(_, _, cols, _), _ ->
            let hasChecksOrFks =
                cols |> List.exists (fun c ->
                    c.CheckConstraint.IsSome
                    || (match c.KeyRole with ForeignKey _ | PrimaryAndForeignKey _ -> true | _ -> false))
            if hasChecksOrFks then
                ConditionalFidelity "Relational FK/CHECK enforced at PG authority; CDC carries LSN envelope"
            else
                ExactFidelity
        | _, OpenSearch, _, OpenSearchIndex(_, hasNested, Some joinRel, _, _) ->
            ConditionalFidelity("Requires explicit ?routing= co-location for join " + joinRel)
        | _, OpenSearch, _, OpenSearchIndex(_, true, None, _, _) ->
            ConditionalFidelity "Requires Filter.nested queries to avoid cross-element false matches"
        | Postgres, OpenSearch, _, _
        | Kafka, OpenSearch, _, _
        | DuckDb, OpenSearch, _, _ ->
            ApproximateFidelity "Document projection drops relational ACID locks; monotonic LSN/version guard advised"
        | _, Valkey, _, ValkeyKeyspace(_, _, ttlOpt) ->
            match ttlOpt with
            | Some ttl -> ConditionalFidelity("Hot cache projection bounded by " + ttl + " / monotonic LSN")
            | None -> ConditionalFidelity "Derived keyspace cache; guard stale overwrites via monotonic LSN/version"
        | Postgres, DuckDb, _, _
        | Kafka, DuckDb, _, _ ->
            ExactFidelity
        | a, b, _, _ when a = b ->
            ExactFidelity
        | _ ->
            ApproximateFidelity "Cross-store projection boundary"

    let private detectProjectCycles (projects: ProjectFact list) : string list list =
        let nameByPath =
            projects
            |> List.map (fun p -> (p.RelativePath.Replace('\\', '/').ToLowerInvariant(), p.Name))
            |> Map.ofList
        let nameSet = projects |> List.map _.Name |> Set.ofList
        let adj =
            projects
            |> List.map (fun p ->
                let targets =
                    p.ProjectReferences
                    |> List.choose (fun r ->
                        let norm = r.Replace('\\', '/').ToLowerInvariant()
                        match Map.tryFind norm nameByPath with
                        | Some n -> Some n
                        | None ->
                            let stem =
                                let file = norm.Split('/') |> Array.last
                                if file.Contains('.') then file.Substring(0, file.LastIndexOf('.')) else file
                            projects
                            |> List.tryFind (fun candidate -> candidate.Name.Equals(stem, StringComparison.OrdinalIgnoreCase))
                            |> Option.map _.Name)
                    |> List.filter (fun t -> nameSet.Contains t && t <> p.Name)
                    |> List.distinct
                (p.Name, targets))
            |> Map.ofList

        let rec dfs (visited: Set<string>) (stack: string list) (node: string) : string list list =
            let neighbors = Map.tryFind node adj |> Option.defaultValue []
            neighbors
            |> List.collect (fun next ->
                match stack |> List.tryFindIndex ((=) next) with
                | Some idx ->
                    let cycle = (next :: (stack |> List.take (idx + 1))) |> List.rev
                    [ cycle ]
                | None ->
                    if visited.Contains next then []
                    else dfs (visited.Add next) (next :: stack) next)

        projects
        |> List.collect (fun p -> dfs (Set.singleton p.Name) [ p.Name ] p.Name)
        |> List.distinctBy (fun cyc -> cyc |> List.sort |> String.concat "|")

    let build (facts: WorkspaceFacts) : StitchedSystemGraph =
        let projectsById = facts.Projects |> List.map (fun p -> (p.Id, p)) |> Map.ofList

        // 1. Deduplicate and merge data resources by canonical store+name identity
        let mergedPairs =
            facts.DataResources
            |> List.groupBy canonicalResourceKey
            |> List.map (fun (_, grp) -> mergeResourceGroup grp)

        let idRemap =
            mergedPairs
            |> List.collect (fun (canonical, oldIds) ->
                oldIds |> List.map (fun oldId -> (oldId, canonical.Id)))
            |> Map.ofList

        let mergedResources = mergedPairs |> List.map fst
        let resourcesById = mergedResources |> List.map (fun r -> (r.Id, r)) |> Map.ofList

        // 2. Remap and deduplicate data accesses
        let normalizedAccesses =
            facts.DataAccesses
            |> List.choose (fun acc ->
                let targetId = Map.tryFind acc.ResourceId idRemap |> Option.defaultValue acc.ResourceId
                if resourcesById.ContainsKey targetId then
                    Some { acc with ResourceId = targetId }
                else
                    None)
            |> List.groupBy (fun a -> (a.CallerProjectId, a.CallerSymbol, a.ResourceId, a.Operation))
            |> List.map (fun (_, grp) ->
                let best = grp |> List.maxBy (fun x -> EpistemicGrade.rank x.Grade)
                best)

        // 3. Build DI Service -> Implementation map
        let resolvedDiMap =
            facts.DiBindings
            |> List.groupBy _.ServiceType
            |> List.map (fun (svc, bindings) ->
                (svc, bindings |> List.map _.ImplementationType |> List.distinct))
            |> Map.ofList

        // 4. Infer cross-store lineage links: whenever a project/module READS from Store A (or drains WAL / polls Outbox / consumes Kafka)
        //    and WRITES to Store B, stitch Store A -> Store B with HydraLattice Symphony fidelity!
        let crossStoreLinks =
            normalizedAccesses
            |> List.groupBy _.CallerProjectId
            |> List.collect (fun (projId, accesses) ->
                let reads =
                    accesses
                    |> List.filter (fun a -> not (DataOperationKind.isWrite a.Operation))
                let writes =
                    accesses
                    |> List.filter (fun a -> DataOperationKind.isWrite a.Operation)

                // Also link Postgres table writes -> WAL replication slots or Outbox tables in the same DB!
                let pgTableWrites =
                    writes
                    |> List.filter (fun w ->
                        match Map.tryFind w.ResourceId resourcesById with
                        | Some r ->
                            match r.Detail with
                            | RelationalTable(_, _, _, false) when r.Store = Postgres -> true
                            | _ -> false
                        | None -> false)

                let walReads =
                    reads
                    |> List.filter (fun r -> r.Operation = DrainWalSlot)

                let directCrossLinks =
                    [ for r in reads do
                          for w in writes do
                              if r.ResourceId <> w.ResourceId then
                                  match Map.tryFind r.ResourceId resourcesById, Map.tryFind w.ResourceId resourcesById with
                                  | Some srcRes, Some dstRes when srcRes.Store <> dstRes.Store || r.Operation = DrainWalSlot || r.Operation = PollOutbox ->
                                      let sameModule =
                                          r.CallerSymbol = w.CallerSymbol
                                          || r.Operation = DrainWalSlot
                                          || r.Operation = ConsumeTopic
                                          || r.Operation = PollOutbox
                                          || w.Operation = BatchAnalyticsSql
                                          || w.Operation = ParquetWrite
                                      if sameModule then
                                          let fidelity = classifyCrossStoreFidelity srcRes dstRes
                                          let grade = EpistemicGrade.weakestAlongPath r.Grade w.Grade
                                          let mech = DataOperationKind.shortVerb r.Operation + " -> " + DataOperationKind.shortVerb w.Operation
                                          yield
                                              { FromResourceId = srcRes.Id
                                                ToResourceId = dstRes.Id
                                                ViaProjectId = projId
                                                ViaSymbol = w.CallerSymbol
                                                Mechanism = mech
                                                Fidelity = fidelity
                                                Grade = grade }
                                  | _ -> () ]

                let pgToWalLinks =
                    [ for pw in pgTableWrites do
                          for wr in walReads do
                              match Map.tryFind pw.ResourceId resourcesById, Map.tryFind wr.ResourceId resourcesById with
                              | Some tblRes, Some slotRes when pw.ResourceId <> wr.ResourceId ->
                                  yield
                                      { FromResourceId = tblRes.Id
                                        ToResourceId = slotRes.Id
                                        ViaProjectId = projId
                                        ViaSymbol = wr.CallerSymbol
                                        Mechanism = "PG WAL logical replication"
                                        Fidelity = ExactFidelity
                                        Grade = EpistemicGrade.weakestAlongPath pw.Grade wr.Grade }
                              | _ -> () ]

                directCrossLinks @ pgToWalLinks)
            |> List.distinctBy (fun l -> (l.FromResourceId, l.ToResourceId, l.Mechanism))

        // 5. Detect Functional Core -> Imperative Store / External HTTP boundary leaks
        let boundaryViolations =
            let coreDataLeaks =
                normalizedAccesses
                |> List.choose (fun acc ->
                    match Map.tryFind acc.CallerProjectId projectsById with
                    | Some proj when proj.Role = FunctionalCore ->
                        let resName =
                            Map.tryFind acc.ResourceId resourcesById
                            |> Option.map _.DisplayName
                            |> Option.defaultValue acc.ResourceId
                        // Pure SQL string generators (like GSTFlow SqlInference or HydraLattice SQL builders) areDeclared/Inferred pure strings unless executing live drivers;
                        // flag actual driver execution or mark clearly.
                        if acc.Grade = Exact then
                            Some
                                { ProjectId = proj.Id
                                  ProjectName = proj.Name
                                  CallerSymbol = acc.CallerSymbol
                                  ForbiddenTarget = resName
                                  Reason = "FunctionalCore executes direct data-store adapter operation (" + DataOperationKind.shortVerb acc.Operation + ")"
                                  Span = acc.Span }
                        else None
                    | _ -> None)

            let coreHttpLeaks =
                facts.ExternalCalls
                |> List.choose (fun (projId, caller, target, span) ->
                    match Map.tryFind projId projectsById with
                    | Some proj when proj.Role = FunctionalCore ->
                        Some
                            { ProjectId = proj.Id
                              ProjectName = proj.Name
                              CallerSymbol = caller
                              ForbiddenTarget = target
                              Reason = "FunctionalCore references external HTTP/network endpoint directly"
                              Span = span }
                    | _ -> None)

            (coreDataLeaks @ coreHttpLeaks)
            |> List.distinctBy (fun v -> (v.ProjectId, v.CallerSymbol, v.ForbiddenTarget))

        // 6. Compute module coupling metrics
        let moduleMetrics =
            let allMods =
                (facts.SymbolDependencies |> List.map (fun d -> (d.FromProjectId, d.FromModuleOrType)))
                @ (facts.SymbolDependencies |> List.map (fun d -> (d.FromProjectId, d.ToModuleOrType)))
                |> List.distinctBy snd

            allMods
            |> List.map (fun (projId, modName) ->
                let fanOut =
                    facts.SymbolDependencies
                    |> List.filter (fun d -> d.FromModuleOrType = modName && d.ToModuleOrType <> modName)
                    |> List.map _.ToModuleOrType
                    |> List.distinct
                    |> List.length
                let fanIn =
                    facts.SymbolDependencies
                    |> List.filter (fun d -> d.ToModuleOrType = modName && d.FromModuleOrType <> modName)
                    |> List.map _.FromModuleOrType
                    |> List.distinct
                    |> List.length
                let total = fanIn + fanOut
                let instab = if total = 0 then 0.0 else Math.Round(float fanOut / float total, 3)
                let role =
                    Map.tryFind projId projectsById
                    |> Option.map _.Role
                    |> Option.defaultValue ApplicationOrchestrator
                { Id = modName
                  Name = modName
                  ProjectId = projId
                  Role = role
                  FanIn = fanIn
                  FanOut = fanOut
                  Instability = instab })
            |> List.sortByDescending (fun m -> m.FanIn + m.FanOut)

        { Raw = facts
          ProjectsById = projectsById
          MergedResources = mergedResources
          ResourcesById = resourcesById
          NormalizedAccesses = normalizedAccesses
          CrossStoreLinks = crossStoreLinks
          ResolvedDiMap = resolvedDiMap
          BoundaryViolations = boundaryViolations
          ProjectCycles = detectProjectCycles facts.Projects
          ModuleMetrics = moduleMetrics }
