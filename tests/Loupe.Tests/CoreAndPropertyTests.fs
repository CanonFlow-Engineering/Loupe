namespace Loupe.Tests

open System
open System.IO
open System.Text.RegularExpressions
open Expecto
open FsCheck
open Loupe.Core
open Loupe.Extract.FSharp

module CoreAndPropertyTests =

    let private archifyIdRegex = Regex("^[a-zA-Z][a-zA-Z0-9_-]*$", RegexOptions.Compiled)

    let private dummySpan = SourceSpan.normalize "src/Sample.fs" 10 20 "Sample"

    let private fsCheckConfig =
        { Config.QuickThrowOnFailure with
            MaxTest = 150
            QuietOnSuccess = true }

    let private checkProperty (name: string) (prop: 'a) =
        testCase name (fun () -> Check.One(fsCheckConfig, prop))

    let private mkSyntheticWorkspace (projectCount: int) (storeResourceCount: int) : WorkspaceFacts =
        let pCount = max 1 (min 50 (abs projectCount % 48 + 1))
        let rCount = min 20 (abs storeResourceCount % 18)
        let roles = [| EntrySurface; FunctionalCore; ApplicationOrchestrator; PersistenceAdapter; WorkerOrPipeline |]
        let stores = [| Postgres; Valkey; OpenSearch; Kafka; DuckDb |]

        let projects =
            [ for i in 1 .. pCount ->
                  let pName = sprintf "Sub%d.Mod%d" (i % 6) i
                  { Id = Grouping.sanitizeId "p" pName
                    Name = pName
                    RelativePath = sprintf "src/%s/%s.fsproj" pName pName
                    Language = if i % 2 = 0 then FSharp else CSharp
                    Role = roles.[i % roles.Length]
                    TargetFrameworks = [ "net11.0" ]
                    ProjectReferences = []
                    PackageReferences = []
                    FileCount = 3
                    LinesOfCode = 120 * i
                    BoundaryOrigin = "synthetic" } ]

        let resources =
            [ for j in 1 .. rCount ->
                  let sk = stores.[j % stores.Length]
                  let rName = sprintf "res_%d" j
                  let detail =
                      match sk with
                      | Postgres ->
                          RelationalTable(
                              "app",
                              rName,
                              [ { Name = "id"; DataType = "uuid"; IsNullable = false; KeyRole = PrimaryKey; CheckConstraint = None } ],
                              j % 4 = 0
                          )
                      | Kafka -> KafkaTopic("events." + rName, [])
                      | Valkey -> ValkeyKeyspace("cache:" + rName, "String", Some "PT5M")
                      | OpenSearch -> OpenSearchIndex("idx-" + rName, j % 2 = 0, None, None, [])
                      | _ -> DuckDbDataset(rName + ".parquet", "Parquet", [])
                  { Id = Grouping.sanitizeId "r" rName
                    Store = sk
                    DisplayName = rName
                    DomainTag = "app"
                    Detail = detail
                    Grade = Exact
                    Span = dummySpan } ]

        let accesses =
            [ for j in 0 .. (resources.Length - 1) ->
                  let p = projects.[j % projects.Length]
                  let r = resources.[j]
                  { CallerProjectId = p.Id
                    CallerSymbol = p.Name + ".Handler"
                    ResourceId = r.Id
                    Operation = if j % 2 = 0 then TableInsert else TableSelect
                    PayloadType = None
                    Grade = Exact
                    TransactionalNote = None
                    Span = dummySpan } ]

        { Title = "SyntheticSystem"
          TargetPath = "/synthetic"
          Git = None
          Projects = projects
          Endpoints = []
          DomainTypes = []
          SmartConstructors = []
          DataResources = resources
          DataAccesses = accesses
          DiBindings = []
          SymbolDependencies = []
          ExternalCalls = []
          StubsAndWarnings = []
          AssaySummaries = []
          SourceFiles = []
          FileDependencies = []
          FunctionMetrics = [] }

    let tests =
        testList "Loupe Core, Property & Extractor Suite" [

            checkProperty "P1: sanitizeId and makeUniqueIds always yield valid collision-free Archify IDs" (fun (rawInputs: string list) ->
                let items =
                    rawInputs
                    |> List.truncate 40
                    |> List.mapi (fun idx s ->
                        let safeInput = if isNull s then "" else s
                        (idx, Grouping.sanitizeId "n" safeInput))
                let allocated = Grouping.makeUniqueIds items
                let ids = allocated |> List.map snd
                let allMatchSchema = ids |> List.forall (fun id -> archifyIdRegex.IsMatch id && id.Length <= 56)
                let distinctLower = ids |> List.map _.ToLowerInvariant() |> List.distinct |> List.length
                allMatchSchema && distinctLower = ids.Length)

            checkProperty "P2: EpistemicGrade merge and weakestAlongPath obey semilattice invariants" (fun (g1: EpistemicGrade) (g2: EpistemicGrade) (g3: EpistemicGrade) ->
                let commMerge = EpistemicGrade.merge g1 g2 = EpistemicGrade.merge g2 g1
                let assocMerge = EpistemicGrade.merge (EpistemicGrade.merge g1 g2) g3 = EpistemicGrade.merge g1 (EpistemicGrade.merge g2 g3)
                let idemMerge = EpistemicGrade.merge g1 g1 = g1
                let commWeak = EpistemicGrade.weakestAlongPath g1 g2 = EpistemicGrade.weakestAlongPath g2 g1
                let assocWeak = EpistemicGrade.weakestAlongPath (EpistemicGrade.weakestAlongPath g1 g2) g3 = EpistemicGrade.weakestAlongPath g1 (EpistemicGrade.weakestAlongPath g2 g3)
                let bounded = EpistemicGrade.rank (EpistemicGrade.weakestAlongPath g1 g2) <= EpistemicGrade.rank (EpistemicGrade.merge g1 g2)
                commMerge && assocMerge && idemMerge && commWeak && assocWeak && bounded)

            checkProperty "P3: Grouping.buildAtlasPlan enforces L0 cognitive node budget and valid boundary/edge references" (fun (projSeed: int) (resSeed: int) ->
                let ws = mkSyntheticWorkspace projSeed resSeed
                let graph = Stitcher.build ws
                let plan = Grouping.buildAtlasPlan graph
                let nodeIds = plan.Overview.Nodes |> List.map _.Id |> Set.ofList
                let withinBudget = plan.Overview.Nodes.Length >= 1 && plan.Overview.Nodes.Length <= Grouping.maxOverviewNodes
                let validBoundaries =
                    plan.Overview.Boundaries
                    |> List.forall (fun b -> b.MemberIds |> List.forall nodeIds.Contains)
                let validEdges =
                    plan.Overview.Connections
                    |> List.forall (fun c -> nodeIds.Contains c.FromId && nodeIds.Contains c.ToId && c.FromId <> c.ToId)
                withinBudget && validBoundaries && validEdges)

            checkProperty "P4: ERD domain grouping places each tag in a single solid column with valid FK targets" (fun (resSeed: int) ->
                let ws = mkSyntheticWorkspace 4 (max 1 (abs resSeed % 14 + 1))
                let plan = ws |> Stitcher.build |> Grouping.buildAtlasPlan
                match plan.Erd with
                | None -> true
                | Some erd ->
                    let byTag = erd.Entities |> List.groupBy _.DomainTag
                    let solidRectangles =
                        byTag
                        |> List.forall (fun (_, members) ->
                            let cols = members |> List.map _.Col |> List.distinct
                            let rows = members |> List.map _.Row |> List.sort
                            cols.Length = 1 && rows = [ 0 .. members.Length - 1 ])
                    let entMap = erd.Entities |> List.map (fun e -> (e.Id, e)) |> Map.ofList
                    let validFks =
                        erd.Entities
                        |> List.forall (fun e ->
                            e.Columns
                            |> List.forall (fun c ->
                                match c.KeyRole with
                                | ForeignKey refStr | PrimaryAndForeignKey refStr ->
                                    let parts = refStr.Split('.')
                                    parts.Length = 2 && entMap.ContainsKey parts.[0]
                                | _ -> true))
                    solidRectangles && validFks)

            checkProperty "P5: SourceSpan.normalize bounds line ranges >= 1 and labels <= 46 chars" (fun (rawPath: string) (s: int) (e: int) (lbl: string) ->
                let p = if isNull rawPath then "" else rawPath
                let l = if isNull lbl then "" else lbl
                let norm = SourceSpan.normalize p s e l
                norm.StartLine >= 1
                && norm.EndLine >= norm.StartLine
                && norm.Label.Length >= 1
                && norm.Label.Length <= 46
                && not (norm.Path.Contains("\\")))

            checkProperty "P6: Duplicate DataAccessFacts are idempotently deduplicated to strongest EpistemicGrade" (fun (g1: EpistemicGrade) (g2: EpistemicGrade) ->
                let ws = mkSyntheticWorkspace 2 2
                let acc1 = ws.DataAccesses.Head
                let dupLow = { acc1 with Grade = g1 }
                let dupHigh = { acc1 with Grade = g2 }
                let wsWithDups = { ws with DataAccesses = dupLow :: dupHigh :: ws.DataAccesses.Tail }
                let gSingle = Stitcher.build { ws with DataAccesses = [ { acc1 with Grade = EpistemicGrade.merge g1 g2 } ] @ ws.DataAccesses.Tail }
                let gDup = Stitcher.build wsWithDups
                gDup.NormalizedAccesses.Length = gSingle.NormalizedAccesses.Length
                && (gDup.NormalizedAccesses |> List.find (fun a -> a.ResourceId = acc1.ResourceId && a.Operation = acc1.Operation)).Grade = EpistemicGrade.merge g1 g2)

            testCase "U7: SqlParser extracts DDL columns, FKs, outbox tables, advisory locks, WAL slots, and DuckDB Parquet ops" <| fun () ->
                let sql =
                    """
                    CREATE TABLE IF NOT EXISTS expense_claims (
                      id uuid PRIMARY KEY,
                      version integer NOT NULL CHECK(version > 0),
                      document text NOT NULL
                    );
                    CREATE TABLE IF NOT EXISTS expense_outbox (
                      claim_id uuid PRIMARY KEY REFERENCES expense_claims(id),
                      status text NOT NULL,
                      idempotency_key text NOT NULL UNIQUE
                    );
                    SELECT pg_advisory_xact_lock(714023119);
                    INSERT INTO expense_outbox(claim_id, status, idempotency_key) VALUES ($1, 'Pending', $2) ON CONFLICT DO NOTHING;
                    SELECT slot_name FROM pg_create_logical_replication_slot('tradepulse_cdc', 'test_decoding');
                    SELECT * FROM read_parquet('verdicts.parquet');
                    COPY (SELECT * FROM expense_claims) TO 'claims_export.parquet' (FORMAT PARQUET);
                    """
                let parsed = SqlParser.parseSqlText "public" sql
                Expect.equal parsed.CreatedTables.Length 2 "Expected two DDL tables"
                let (_, outboxName, outboxCols, isOutbox) = parsed.CreatedTables.[1]
                Expect.equal outboxName "expense_outbox" "Second table is expense_outbox"
                Expect.isTrue isOutbox "Detected outbox naming convention"
                Expect.equal outboxCols.[0].KeyRole (PrimaryAndForeignKey "expense_claims.id") "Detected composite PK+FK on claim_id"
                Expect.equal parsed.ReplicationSlots [ ("tradepulse_cdc", "test_decoding") ] "Extracted logical replication slot"
                Expect.contains parsed.ParquetDatasets ("verdicts.parquet", ParquetRead) "Extracted DuckDB read_parquet"
                Expect.contains parsed.ParquetDatasets ("claims_export.parquet", ParquetWrite) "Extracted DuckDB COPY parquet"
                Expect.isTrue (parsed.TableOps |> List.exists (fun (_, _, op, _) -> op = AppendOutbox)) "Detected AppendOutbox operation"
                Expect.isTrue (parsed.TableOps |> List.exists (fun (_, _, op, _) -> op = AcquireAdvisoryLock)) "Detected pg_advisory_xact_lock"

            testCase "U8: SqlParser detects read-only PostgreSQL preflight session checks" <| fun () ->
                let sql = "SELECT current_user, current_setting('transaction_read_only') = 'on' AS tx_ro FROM pg_class;"
                let parsed = SqlParser.parseSqlText "tradepulse" sql
                Expect.isTrue (parsed.TableOps |> List.exists (fun (_, _, op, _) -> op = ReadOnlyPreflight)) "Detected ReadOnlyPreflight"

            testCase "U9: Stitcher merges duplicate resources, links cross-store CDC hops, classifies Symphony fidelity, and flags Core leaks" <| fun () ->
                let coreProj =
                    { Id = "p_core"; Name = "Order.Domain"; RelativePath = "src/Order.Domain.fsproj"; Language = FSharp
                      Role = FunctionalCore; TargetFrameworks = [ "net11.0" ]; ProjectReferences = [ "src/Order.Api.fsproj" ]
                      PackageReferences = []; FileCount = 2; LinesOfCode = 200; BoundaryOrigin = ".fsassayrc (Core)" }
                let apiProj =
                    { Id = "p_api"; Name = "Order.Api"; RelativePath = "src/Order.Api.fsproj"; Language = FSharp
                      Role = EntrySurface; TargetFrameworks = [ "net11.0" ]; ProjectReferences = [ "src/Order.Domain.fsproj" ]
                      PackageReferences = []; FileCount = 3; LinesOfCode = 350; BoundaryOrigin = ".fsassayrc (Shell)" }
                let pgInferred =
                    { Id = "pg1"; Store = Postgres; DisplayName = "orders"; DomainTag = "public"
                      Detail = RelationalTable("public", "orders", [], false); Grade = Inferred; Span = dummySpan }
                let pgExact =
                    { Id = "pg2"; Store = Postgres; DisplayName = "public.orders"; DomainTag = "public"
                      Detail = RelationalTable("public", "orders", [ { Name = "order_id"; DataType = "varchar"; IsNullable = false; KeyRole = PrimaryKey; CheckConstraint = Some "len > 0" } ], false)
                      Grade = Exact; Span = dummySpan }
                let walSlot =
                    { Id = "wal1"; Store = Postgres; DisplayName = "WAL slot: orders_cdc"; DomainTag = "cdc"
                      Detail = ReplicationSlot("orders_cdc", "test_decoding"); Grade = Exact; Span = dummySpan }
                let kafkaTopic =
                    { Id = "k1"; Store = Kafka; DisplayName = "orders.cdc.v1"; DomainTag = "kafka"
                      Detail = KafkaTopic("orders.cdc.v1", []); Grade = Exact; Span = dummySpan }
                let osIdx =
                    { Id = "os1"; Store = OpenSearch; DisplayName = "orders-dossiers"; DomainTag = "opensearch"
                      Detail = OpenSearchIndex("orders-dossiers", true, None, None, []); Grade = Exact; Span = dummySpan }

                let accesses =
                    [ { CallerProjectId = "p_core"; CallerSymbol = "Order.Domain.BadIo"; ResourceId = "pg1"; Operation = TableSelect; PayloadType = None; Grade = Exact; TransactionalNote = None; Span = dummySpan }
                      { CallerProjectId = "p_api"; CallerSymbol = "Order.Api.Store"; ResourceId = "pg2"; Operation = TableInsert; PayloadType = None; Grade = Exact; TransactionalNote = None; Span = dummySpan }
                      { CallerProjectId = "p_api"; CallerSymbol = "Order.Api.Cdc"; ResourceId = "wal1"; Operation = DrainWalSlot; PayloadType = None; Grade = Exact; TransactionalNote = None; Span = dummySpan }
                      { CallerProjectId = "p_api"; CallerSymbol = "Order.Api.Cdc"; ResourceId = "k1"; Operation = PublishTopic; PayloadType = None; Grade = Exact; TransactionalNote = None; Span = dummySpan }
                      { CallerProjectId = "p_api"; CallerSymbol = "Order.Api.Projector"; ResourceId = "k1"; Operation = ConsumeTopic; PayloadType = None; Grade = Exact; TransactionalNote = None; Span = dummySpan }
                      { CallerProjectId = "p_api"; CallerSymbol = "Order.Api.Projector"; ResourceId = "os1"; Operation = IndexBulkWrite; PayloadType = None; Grade = Exact; TransactionalNote = None; Span = dummySpan } ]

                let ws =
                    { Title = "OrderTest"; TargetPath = "/tmp/orders"; Git = None
                      Projects = [ coreProj; apiProj ]; Endpoints = []; DomainTypes = []; SmartConstructors = []
                      DataResources = [ pgInferred; pgExact; walSlot; kafkaTopic; osIdx ]
                      DataAccesses = accesses; DiBindings = []; SymbolDependencies = []; ExternalCalls = []; StubsAndWarnings = []; AssaySummaries = []
                      SourceFiles = []; FileDependencies = []; FunctionMetrics = [] }

                let stitched = Stitcher.build ws
                Expect.equal stitched.MergedResources.Length 4 "pgInferred and pgExact merged into 1 canonical table"
                Expect.isNonEmpty stitched.ProjectCycles "Detected mutual project cycle Order.Domain <-> Order.Api"
                Expect.equal stitched.BoundaryViolations.Length 1 "Detected FunctionalCore direct store access leak"
                Expect.isTrue (stitched.CrossStoreLinks |> List.exists (fun l -> l.ToResourceId = "os1")) "Stitched Kafka -> OpenSearch projection link"
                let osLink = stitched.CrossStoreLinks |> List.find (fun l -> l.ToResourceId = "os1")
                match osLink.Fidelity with
                | ConditionalFidelity note -> Expect.stringContains note "nested" "Classified nested OpenSearch projection fidelity"
                | other -> failtestf "Expected ConditionalFidelity for nested OpenSearch index, got %A" other

            testCase "U10: CrossStoreFidelity classifies OpenSearch ?routing= parent-child join indices and PG->DuckDB exactness" <| fun () ->
                let pgRes =
                    { Id = "p1"; Store = Postgres; DisplayName = "orders"; DomainTag = "public"
                      Detail = RelationalTable("public", "orders", [], false); Grade = Exact; Span = dummySpan }
                let duckRes =
                    { Id = "d1"; Store = DuckDb; DisplayName = "orders.parquet"; DomainTag = "duckdb"
                      Detail = DuckDbDataset("orders.parquet", "Parquet", []); Grade = Exact; Span = dummySpan }
                let joinOs =
                    { Id = "j1"; Store = OpenSearch; DisplayName = "ledger-join"; DomainTag = "os"
                      Detail = OpenSearchIndex("ledger-join", false, Some "order->settlement", None, []); Grade = Declared; Span = dummySpan }
                Expect.equal (Stitcher.classifyCrossStoreFidelity pgRes duckRes) ExactFidelity "PG -> DuckDB Parquet preserves exact analytical fidelity"
                match Stitcher.classifyCrossStoreFidelity pgRes joinOs with
                | ConditionalFidelity msg -> Expect.stringContains msg "?routing=" "Parent-child join index warns on ?routing= shard co-location"
                | other -> failtestf "Expected ConditionalFidelity for join index, got %A" other

            testCase "U11: ArchifyEmitter produces valid JSON strings for architecture, dataflow, lifecycle, and erd" <| fun () ->
                let ws = mkSyntheticWorkspace 4 6
                let withDu =
                    { ws with
                        DomainTypes =
                          [ { Id = "du_status"; ProjectId = ws.Projects.Head.Id; FullName = "Demo.Status"; ShortName = "Status"
                              Kind = FSharpDiscriminatedUnion
                              Cases = [ { Name = "Draft"; Fields = [] }; { Name = "Submitted"; Fields = [] }; { Name = "Approved"; Fields = [] } ]
                              Transitions = [ { FromState = "Draft"; ToState = "Submitted"; Trigger = "submit"; IsErrorOrGuard = false; Grade = Exact; Span = dummySpan } ]
                              SmartConstructors = []; Span = dummySpan } ] }
                let graph = Stitcher.build withDu
                let plan = Grouping.buildAtlasPlan graph
                use docArch = System.Text.Json.JsonDocument.Parse(ArchifyEmitter.emitOverviewArchitectureJson None plan.Overview)
                use docDf = System.Text.Json.JsonDocument.Parse(ArchifyEmitter.emitDataflowJson None "overview.html" plan.Dataflow)
                use docLc = System.Text.Json.JsonDocument.Parse(ArchifyEmitter.emitLifecycleJson None "overview.html" plan.Lifecycles.Head)
                use docErd = System.Text.Json.JsonDocument.Parse(ArchifyEmitter.emitErdJson "overview.html" plan.Erd.Value)
                Expect.equal (docArch.RootElement.GetProperty("diagram_type").GetString()) "architecture" "Valid architecture JSON"
                Expect.equal (docDf.RootElement.GetProperty("diagram_type").GetString()) "dataflow" "Valid dataflow JSON"
                Expect.equal (docLc.RootElement.GetProperty("schema_version").GetInt32()) 3 "Lifecycle uses schema_version 3"
                Expect.equal (docErd.RootElement.GetProperty("diagram_type").GetString()) "erd" "Valid ERD JSON"

            testCase "U12: ArchifyEmitter Sonde probe skeleton enforces read-only SQL and non-committing Kafka rules" <| fun () ->
                let ws = mkSyntheticWorkspace 3 5
                let sondeMd = ws |> Stitcher.build |> ArchifyEmitter.emitSondeProbeSkeleton
                Expect.stringContains sondeMd "transaction_read_only = on" "Includes PG read-only preflight notice"
                Expect.stringContains sondeMd "never join a consumer group or commit offsets" "Includes Kafka read-only safety rule"
                Expect.stringContains sondeMd "QueryWatermarkOffsets" "Uses manual partition watermark inspection"

            testCase "U13: ArchifyEmitter Explainer Markdown avoids raw angle brackets and includes @diagram embeds" <| fun () ->
                let ws = { mkSyntheticWorkspace 3 5 with Title = "Generic<Order>" }
                let plan = ws |> Stitcher.build |> Grouping.buildAtlasPlan
                let md = ArchifyEmitter.emitExplainerMarkdown "overview.architecture.json" "flow.dataflow.json" plan
                Expect.stringContains md "@diagram architecture" "Embeds overview architecture spec"
                Expect.stringContains md "@diagram dataflow" "Embeds dataflow spec"
                Expect.isFalse (md.Contains("<Order>")) "Strips bare angle brackets that would fail Explainer HTML check"

            testCase "U14: CSharpExtractor parses C# 15 native unions, transitions, Minimal API MapGroup routes, DI bindings, and inline SQL" <| fun () ->
                let tempDir = Path.Combine(Path.GetTempPath(), "loupe-cs15-test-" + Guid.NewGuid().ToString("N"))
                Directory.CreateDirectory(tempDir) |> ignore
                try
                    File.WriteAllText(
                        Path.Combine(tempDir, "MiniSample.csproj"),
                        """<Project Sdk="Microsoft.NET.Sdk.Web"><PropertyGroup><TargetFramework>net11.0</TargetFramework><LangVersion>15.0</LangVersion></PropertyGroup></Project>"""
                    )
                    File.WriteAllText(
                        Path.Combine(tempDir, "Program.cs"),
                        """
                        using Microsoft.AspNetCore.Builder;
                        using Microsoft.Extensions.DependencyInjection;
                        namespace MiniSample;
                        public sealed record Draft;
                        public sealed record Submitted;
                        public sealed record Approved(string By);
                        public readonly union TicketState(Draft, Submitted, Approved);
                        public sealed record SubmitCmd;
                        public sealed record ApproveCmd(string Actor);
                        public readonly union TicketCmd(SubmitCmd, ApproveCmd);
                        public interface IStore {}
                        public sealed class PgStore : IStore {
                            public void Init() {
                                CreateCommand("CREATE TABLE IF NOT EXISTS tickets (id uuid PRIMARY KEY); INSERT INTO tickets VALUES ($1);");
                            }
                            private void CreateCommand(string sql) {}
                        }
                        public static class Workflow {
                            public static TicketState Step(TicketState st, TicketCmd cmd) => cmd switch {
                                SubmitCmd when st is Draft => new Submitted(),
                                ApproveCmd a when st is Submitted => new Approved(a.Actor),
                                _ => st
                            };
                        }
                        public static class Entry {
                            public static void Configure(WebApplication app, IServiceCollection services) {
                                services.AddSingleton<IStore, PgStore>();
                                var api = app.MapGroup("/api").RequireAuthorization();
                                api.MapPost("/tickets", () => "ok");
                            }
                        }
                        """
                    )
                    let facts = WorkspaceScanner.scanWorkspace tempDir (Some "MiniSample")
                    Expect.equal facts.Projects.Length 1 "Extracted 1 C# 15 project"
                    let ticketUnion = facts.DomainTypes |> List.tryFind (fun d -> d.ShortName = "TicketState")
                    Expect.isSome ticketUnion "Extracted C# 15 native union TicketState"
                    Expect.equal ticketUnion.Value.Cases.Length 3 "Extracted all 3 union cases"
                    Expect.isNonEmpty ticketUnion.Value.Transitions "Extracted state transitions Draft -> Submitted -> Approved"
                    Expect.isTrue (facts.DiBindings |> List.exists (fun b -> b.ServiceType.EndsWith("IStore") && b.ImplementationType.EndsWith("PgStore"))) "Extracted AddSingleton<IStore, PgStore> DI binding"
                    Expect.isTrue (facts.Endpoints |> List.exists (fun e -> e.Summary.Contains("POST /api/tickets") && e.Summary.Contains("RequireAuthorization"))) "Extracted MapGroup + MapPost + RequireAuthorization route"
                    Expect.isTrue (facts.DataResources |> List.exists (fun r -> r.DisplayName = "tickets")) "Extracted inline CREATE TABLE tickets"
                finally
                    if Directory.Exists tempDir then Directory.Delete(tempDir, true)

            testCase "U15: FSharpAstExtractor parses F# Discriminated Unions, transitions, smart ctors, MCP tools, and stubs" <| fun () ->
                let tempDir = Path.Combine(Path.GetTempPath(), "loupe-fs11-test-" + Guid.NewGuid().ToString("N"))
                Directory.CreateDirectory(tempDir) |> ignore
                try
                    File.WriteAllText(
                        Path.Combine(tempDir, "MiniCore.Domain.fsproj"),
                        """<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup><ItemGroup><Compile Include="Domain.fs" /></ItemGroup></Project>"""
                    )
                    File.WriteAllText(
                        Path.Combine(tempDir, "Domain.fs"),
                        """
                        namespace MiniCore.Domain
                        open System
                        type CaseStatus =
                            | Proposed of string
                            | Reviewed of string
                            | Verified of string
                        module Token =
                            let create (s: string) : Result<string, string> =
                                if String.IsNullOrWhiteSpace s then Error "empty" else Ok s
                        module Flow =
                            let mcpTool = "hallmark_plan"
                            let review status =
                                match status with
                                | Proposed x -> Ok(Reviewed x)
                                | _ -> Error "invalid"
                            let admit status =
                                match status with
                                | Reviewed x -> Ok(Verified x)
                                | _ -> Error "invalid"
                            let futureFeature () : unit =
                                raise (NotImplementedException("stubbed"))
                        """
                    )
                    let facts = WorkspaceScanner.scanWorkspace tempDir (Some "MiniCore")
                    Expect.equal facts.Projects.Length 1 "Extracted 1 F# project"
                    let du = facts.DomainTypes |> List.tryFind (fun d -> d.ShortName = "CaseStatus")
                    Expect.isSome du "Extracted F# DU CaseStatus"
                    Expect.equal du.Value.Cases.Length 3 "Extracted Proposed, Reviewed, Verified"
                    Expect.isTrue (du.Value.Transitions |> List.exists (fun t -> t.FromState = "Proposed" && t.ToState = "Reviewed" && t.Trigger = "review")) "Extracted Proposed --[review]--> Reviewed"
                    Expect.isTrue (du.Value.Transitions |> List.exists (fun t -> t.FromState = "Reviewed" && t.ToState = "Verified" && t.Trigger = "admit")) "Extracted Reviewed --[admit]--> Verified"
                    Expect.isNonEmpty facts.SmartConstructors "Detected Token.create smart constructor"
                    Expect.isTrue (facts.Endpoints |> List.exists (fun e -> e.Kind = McpTool "hallmark_plan")) "Detected MCP stdio tool"
                    Expect.equal facts.StubsAndWarnings.Length 1 "Detected NotImplementedException stub"
                finally
                    if Directory.Exists tempDir then Directory.Delete(tempDir, true)

            testCase "U16: WorkspaceScanner detects polyglot Rust Cargo.toml and TypeScript package.json siblings" <| fun () ->
                let tempDir = Path.Combine(Path.GetTempPath(), "loupe-poly-test-" + Guid.NewGuid().ToString("N"))
                Directory.CreateDirectory(Path.Combine(tempDir, "rust", "src")) |> ignore
                Directory.CreateDirectory(Path.Combine(tempDir, "web", "src")) |> ignore
                try
                    File.WriteAllText(Path.Combine(tempDir, "rust", "Cargo.toml"), "[package]\nname = \"operator-cli\"\nversion = \"0.1.0\"\n")
                    File.WriteAllText(Path.Combine(tempDir, "rust", "src", "main.rs"), "fn main() {}\n")
                    File.WriteAllText(Path.Combine(tempDir, "web", "package.json"), "{\"name\":\"ops-workbench\",\"dependencies\":{\"@a2ui/lit\":\"1.0.0\"}}")
                    File.WriteAllText(Path.Combine(tempDir, "web", "src", "app.ts"), "export const x = 1;\n")
                    let facts = WorkspaceScanner.scanWorkspace tempDir (Some "PolyglotTest")
                    Expect.isTrue (facts.Projects |> List.exists (fun p -> p.Language = Rust)) "Detected Rust Cargo crate"
                    Expect.isTrue (facts.Projects |> List.exists (fun p -> p.Language = TypeScript)) "Detected TypeScript A2UI package"
                finally
                    if Directory.Exists tempDir then Directory.Delete(tempDir, true)

            checkProperty "P17: buildSequencePlans produces valid participants, monotonic Y >= 160, and schema-valid JSON" (fun (projSeed: int) (resSeed: int) ->
                let ws = mkSyntheticWorkspace projSeed resSeed
                let graph = Stitcher.build ws
                let seqs = Grouping.buildSequencePlans None graph
                seqs
                |> List.forall (fun sq ->
                    let pIds = sq.Participants |> List.map _.Id |> Set.ofList
                    let ys = sq.Messages |> List.map _.Y
                    let monotonic = ys |> List.pairwise |> List.forall (fun (a, b) -> a >= 160 && b > a)
                    let validActors = sq.Messages |> List.forall (fun m -> pIds.Contains m.FromId && pIds.Contains m.ToId && m.FromId <> m.ToId)
                    use doc = System.Text.Json.JsonDocument.Parse(ArchifyEmitter.emitSequenceJson None (Some "overview.html") sq)
                    pIds.Count >= 2 && not sq.Messages.IsEmpty && monotonic && validActors && doc.RootElement.GetProperty("diagram_type").GetString() = "sequence"))

            testCase "U18: buildSequencePlans filters by --entry substring and stitches DI orchestrator + core + store hops" <| fun () ->
                let baseWs = mkSyntheticWorkspace 3 4
                let apiProj = { baseWs.Projects.[0] with Role = EntrySurface; Name = "Claims.Api" }
                let appProj = { baseWs.Projects.[1] with Role = ApplicationOrchestrator; Name = "Claims.Application" }
                let coreProj = { baseWs.Projects.[2] with Role = FunctionalCore; Name = "Claims.Domain" }
                let ep1 =
                    { Id = "ep_health"; ProjectId = apiProj.Id; OwnerSymbol = "Claims.Api"; Kind = HttpRoute("GET", "/health", None)
                      Summary = "GET /health"; HandlerDependencies = []; Span = dummySpan }
                let ep2 =
                    { Id = "ep_submit"; ProjectId = apiProj.Id; OwnerSymbol = "Claims.Api"; Kind = HttpRoute("POST", "/api/claims", Some "RequireAuthorization")
                      Summary = "POST /api/claims [RequireAuthorization]"; HandlerDependencies = [ "IClaimService" ]; Span = dummySpan }
                let di =
                    { ProjectId = apiProj.Id; ServiceType = "Claims.Application.IClaimService"; ImplementationType = "Claims.Application.ClaimService"; Lifetime = "Scoped"; Span = dummySpan }
                let ws =
                    { baseWs with
                        Projects = [ apiProj; appProj; coreProj ]
                        Endpoints = [ ep1; ep2 ]
                        DiBindings = [ di ] }
                let stitched = Stitcher.build ws
                let filtered = Grouping.buildSequencePlans (Some "/api/claims") stitched
                Expect.equal filtered.Length 1 "Matched single POST /api/claims slice"
                Expect.stringContains filtered.Head.EntrySummary "/api/claims" "Selected requested endpoint"
                Expect.isTrue (filtered.Head.Participants |> List.exists (fun p -> p.Sublabel.Contains("ClaimService"))) "Resolved IClaimService -> ClaimService via DI"

            testCase "U19: Extractors populate SourceFiles, cross-file FileDependencies, and cyclomatic FunctionMetrics" <| fun () ->
                let tempDir = Path.Combine(Path.GetTempPath(), "loupe-wb-test-" + Guid.NewGuid().ToString("N"))
                Directory.CreateDirectory(tempDir) |> ignore
                try
                    File.WriteAllText(
                        Path.Combine(tempDir, "WbSample.fsproj"),
                        """<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup><ItemGroup><Compile Include="A.fs" /><Compile Include="B.fs" /></ItemGroup></Project>"""
                    )
                    File.WriteAllText(
                        Path.Combine(tempDir, "A.fs"),
                        "namespace WbSample\nmodule A =\n    let classify x = if x > 10 then \"high\" elif x > 0 then \"low\" else \"zero\"\n"
                    )
                    File.WriteAllText(
                        Path.Combine(tempDir, "B.fs"),
                        "namespace WbSample\nmodule B =\n    let run v = A.classify v\n"
                    )
                    let facts = WorkspaceScanner.scanWorkspace tempDir (Some "WbSample")
                    Expect.equal facts.SourceFiles.Length 2 "Captured both A.fs and B.fs source files"
                    Expect.isTrue (facts.FileDependencies |> List.exists (fun d -> d.FromFile = "B.fs" && d.ToFile = "A.fs")) "Captured cross-file B.fs -> A.fs symbol call edge"
                    let classifyFn = facts.FunctionMetrics |> List.tryFind (fun m -> m.Name = "classify")
                    Expect.isSome classifyFn "Measured function A.classify"
                    Expect.isGreaterThan classifyFn.Value.Complexity 2 "Cyclomatic complexity reflects branching (> 2)"
                finally
                    if Directory.Exists tempDir then Directory.Delete(tempDir, true)
        ]
