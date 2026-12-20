# Loupe Deep Architecture & Brainstorm Specification

## 1. Architectural Principles

1. **Compiler Truth Before Spectacle:** Inheriting [Archify's first principle](../archify/PRODUCT.md) and CanonFlow's `evidence-bounded-verification` discipline, every node, edge, payload schema, state transition, and source beacon in Loupe carries an explicit **Epistemic Grade** and **Git-pinned source span (`file:line..end_line` + SHA-256)**. Unimplemented stubs (`raise (NotImplementedException())`), unresolved dynamic calls, and inferred string matches are labeled distinctly — never disguised as compiler-proven edges.
2. **Reuse Archify's Entire Validated Visual & Delivery Engine:** Do not reinvent SVG routing, viewport layout checks, dark/light/blueprint themes, Semantic Passport, Reach Share Cards, Story choreography, Explainer boards, or the 2D/3D Code-Analysis Atlas. Preserve [Archify](../archify) (`Apache-2.0` + `NOTICE` + `THIRD_PARTY_NOTICES.md`) as Loupe's rendering and interactive HTML delivery backend, compiling Loupe's typed IR directly into validated Archify JSON schemas (`architecture`, `dataflow`, `sequence`, `workflow`, `lifecycle`, `erd`, `class`, `tree`, `explainer`, `pr-pack`, and `code-analysis` `raw-facts`/`module-graph`/`findings`).
3. **Grouped Human Comprehension Over Flat Hairballs:** Every human-facing diagram enforces a strict cognitive budget (`6–15` primary nodes per canvas, `<= 3` nested boundary strata, one clear left-to-right or top-to-bottom primary narrative) by compiling deep systems into **hierarchical same-folder HTML drilldowns** (`overview.html` -> `subsystem.html` -> `flow.html` / `lifecycle.html` / `erd.html`).
4. **First-Class 5-Store Data Stack Citizenship:** PostgreSQL, Valkey, OpenSearch, Apache Kafka, and DuckDB are not opaque "external boxes." Their schemas, tables, transactional outboxes, WAL slots, keyspaces, TTLs, topics, consumer decoders, index aliases, and Parquet datasets are **first-class typed nodes and cross-service join keys** in Loupe's graph.
5. **Local-First & Offline by Default:** Zero cloud dependencies, zero LLM requirement for core extraction and layout, zero telemetry, and native support for local Git worktrees and local Forgejo (`http://localhost:3000`) links (`link_mode: "local-only"` or Forgejo web links).

---

## 2. System Architecture: Functional Core & Compiler/Renderer Shells

Loupe itself follows `FSharpAssay` Shape New (`fsharp-shape/1.0.0`):

- **`Loupe.Core` (F# 11 Pure Functional Core — zero I/O, zero MSBuild/Roslyn/Node references):**
  - Canonical `LoupeGraph` domain model, scoped entity identities, epistemic grades, cross-service stitching algebra, `HydraLattice` cross-store fidelity evaluator, anti-hairball hierarchical clustering/grouping reducer, flow tracer, DU-to-Lifecycle projector, Hydra-to-ERD projector, Archify IR emitters, and Sonde OKF v3 skeleton emitter.
- **`Loupe.Extract.FSharp` (F# 11 Adapter Shell — `FSharp.Compiler.Service 43.13.404` + `Ionide.ProjInfo.FCS 0.76.0`):**
  - Loads `.slnx`, `.sln`, `.fsproj`, and `.fsx` targets with `keepAssemblyContents = true`; walks `FSharpImplementationFileContents` (`FSharpEntity`, `FSharpMemberOrFunctionOrValue`, `FSharpExpr`); extracts modules, types, DUs, records, smart constructors, functions, computation expressions, `SqlHydra.Query` builders, `NoSqlHydra` calls, Giraffe/ASP.NET/HttpListener/Argu/MCP entrypoints, and raw `Npgsql`/SQL/DuckDB patterns.
- **`Loupe.Extract.CSharp` (C# 15 / F# Interop Shell — Roslyn `Microsoft.CodeAnalysis 5.12.0` + `Microsoft.Build 18.10.1`):**
  - Loads `.slnx`, `.sln`, and `.csproj` compilations (supporting `.NET 11` and **C# 15 `public readonly union` types** via `ITypeSymbol.IsUnion`); runs `IOperation` walkers for DI container registrations (`IServiceCollection`), ASP.NET Core Minimal APIs & Controllers, `BackgroundService` workers, `HttpClient`/gRPC clients, EF Core `DbContext`/`DbSet<T>`, Dapper, `Npgsql`, `Confluent.Kafka`, `StackExchange.Redis`, and `OpenSearch.Client`.
- **`Loupe.Extract.Artifacts` (Adapter Shell — Config, SQL, Contracts & Ecosystem Manifests):**
  - Parses `sqlhydra-*.toml` (`Tomlyn`), `nosqlhydra` `*.json` contracts, OpenAPI 3.0/3.1 & JSON Schema (`Sonde.Core` `HydraTypeMap`), Flyway/DuckDB `.sql` migrations & ETL scripts, `.fsassayrc` / `.csassay*.json` / `.tsassay.json` boundary configs, `*Assay` authority receipts & SARIF 2.1.0, `Hallmark` `workflow-v1.schema.json` manifests, `Sonde` `sonde.md`/`sonde.toml` bundles, and `docker-compose.yml` service topologies.
- **`Loupe.Deliver` (Delivery Shell — Archify Renderer & Verification Bridge):**
  - Invokes the embedded/vendored Archify renderer & `code-analysis` overlay pipeline (`finalize`, `deliver`, `code-analysis`, `delta`, `explainer`, `export-svg`) under pinned Node, injects `canonflow-design` (`DESIGN.md` v0.1.0) theme preset tokens/fonts when selected, verifies commit-pinned source paths via `Waymark` logic, and validates authored web surfaces via `HTML5Assay chain`.
- **`Loupe.Cli` (& optional `Loupe.Mcp` stdio server):**
  - `Argu`-typed CLI (`map`, `flow`, `schema`, `lifecycle`, `check`, `diff`, `explainer`, `emit-sonde`, `doctor`) plus optional stdio JSON-RPC 2.0 MCP server (reusing the `Sonde`/`Hallmark`/`DART` MCP pattern) so coding agents can query reachability, flows, and fresh diagrams interactively.

---

## 3. Canonical Domain Model (`LoupeGraph` IR)

Following `knowledge-graph-engineering` and `functional-domain-modeling`, every entity has a **deterministic, collision-free scoped URI** and every assertion carries **provenance + epistemic certainty**:

### 3.1 Scoped Entity Identities

| Namespace Scheme | Examples | Scope & Deduplication Key |
|---|---|---|
| `sln://<repo>/<slnx>` | `sln://vera/Vera.slnx` | Solution / workspace root |
| `proj://<repo>/<project>` | `proj://tradepulse/TradePulse.Api` | `.fsproj`, `.csproj`, `Cargo.toml` crate, or TS package |
| `sym://<clr-assembly>/<metadata-name>` | `sym://GSTFlow.Rules/GSTFlow.Rules.Compiler.compile` | Unified CLR metadata identity shared across C# Roslyn & F# FCS! |
| `http://<service>/<method>:<route-template>` | `http://ExpenseGuard.Api/POST:/api/claims` | Canonicalized route template |
| `pg://<cluster-or-db>/<schema>.<table>` | `pg://default/tradepulse.buyers`, `pg://vera/vera.outbox` | PostgreSQL table, view, advisory lock, or WAL replication slot |
| `valkey://<instance>/<keyspace-pattern>` | `valkey://default/events:v1:*`, `valkey://default/idem:webhook:*` | Valkey/Redis string keyspace, hash, or stream |
| `opensearch://<cluster>/<index-or-alias>` | `opensearch://default/tradepulse-dossiers` | OpenSearch concrete index or routing alias |
| `kafka://<cluster>/<topic>` | `kafka://default/hydra.events.v1` | Apache Kafka topic (+ consumer group qualifiers on edges) |
| `duckdb://<catalog>/<dataset-or-parquet>` | `duckdb://analytics/verdicts.parquet` | DuckDB table, view, or Parquet dataset pattern |

### 3.2 Epistemic Certainty & Boundary Metadata

```fsharp
type EpistemicGrade =
    | Exact          // Compiler-resolved typed AST symbol or Hydra generated contract literal
    | Declared       // Explicit manifest: sqlhydra.toml, nosqlhydra.json, OpenAPI, Flyway DDL, Hallmark workflow
    | Inferred       // Constant-folded SQL string in Npgsql/Dapper/DuckDB script or route heuristic
    | Stubbed        // Symbol exists, body raises NotImplementedException / TODO stub (e.g. GSTFlow QrDecoder)
    | SondeVerified  // Corroborated by a saved Sonde OKF read-only runtime probe receipt

type ArchitecturalRole =
    | FunctionalCore        // Pure domain logic (.fsassayrc / .csassay.json Core, SN-CORE)
    | ImperativeShell       // Hosting, CLI, HTTP, Worker, UI, MCP adapter (SN-ADAPTER)
    | PersistenceAdapter    // DB / Cache / Search / Columnar gateway
    | MessagingAdapter      // Kafka producer / consumer / CDC / Outbox relay
    | VerificationOrTest    // Unit, property-based (FsCheck), mutation, or Assay harness
```

Every edge (`Calls`, `ImplementsPort`, `RegistersDi`, `ExposesEndpoint`, `CallsHttp`, `ReadsTable`, `InsertsTable`, `UpsertsTable`, `UpdatesTable`, `DeletesTable`, `AcquiresAdvisoryLock`, `AppendsOutbox`, `StreamsWalCdc`, `PublishesTopic`, `ConsumesTopic`, `ReadsKeyspace`, `WritesKeyspace`, `AppendsStream`, `QueriesIndex`, `BulkIndexes`, `SwitchesAlias`, `ReadsParquet`, `WritesParquet`, `TransitionsState`, `ProjectsSchema`) stores:
1. `SourceId` and `TargetId`
2. `Grade : EpistemicGrade`
3. `PayloadType : ClrOrSchemaTypeRef option` (rendered into Archify's `payload` Passport viewer!)
4. `Fidelity : Symphony.Fidelity option` (computed via `HydraLattice` when crossing data stores!)
5. `TransactionalContext : TxBoundary option` (e.g., `AcidTx`, `ReadOnlyTx`, `AdvisoryLocked`, `PostHandlerCommit`, `IdempotentPttl`)
6. `Sources : SourceSpan NonEmptyList` (`Path`, `StartLine`, `EndLine`, `ByteSha256`)

---

## 4. Extraction Rules Across C#, F#, and the 5-Store Stack

### 4.1 F# 11 Typed AST Extractor (`FSharp.Compiler.Service 43.13.404`)
- **Workspace Load:** Uses `Ionide.ProjInfo` (`WorkspaceLoader.Create`) over `.slnx` / `.sln` / `.fsproj` preserving strict F# `<Compile Include="..." />` file order (topological module rank comes for free in F#!).
- **Domain Algebra Extraction:**
  - Discriminated Unions (`entity.IsFSharpUnion`): classifies **State DUs** vs **Command/Event DUs** vs **Outcome/Error DUs** (`Result<'T,'E>`, `RuleOutcome`, `GateOutcome`). Pairs DUs with functions of shape `State -> Command -> Result<State * Event list, Error>` or `RawInput -> Verdict` to auto-emit **L2 `lifecycle` diagrams**.
  - Smart Constructors: detects private/internal single-case DUs or records paired with `Module.create : raw -> Result<DomainType, ValidationError>` (e.g., `GSTIN.create`, `Vera.Domain.Scope.create`, `Wallet.Domain.Debit.create`).
  - Stub Detection: matches `FSharpExprPatterns.Call` to `Operators.raise` / `notImplemented` with `System.NotImplementedException` so stubbed modules (`GSTFlow.Emit` `QrDecoder`, `CffPackager`) render with an explicit `dashed` / `[STUB]` tag.
- **Computation Expressions & Async Pipelines:** Tracks `task {}`, `async {}`, `seq {}`, custom CEs (`selectTask`, `insertTask`, `updateTask`, `deleteTask`, `search`, `esquery`, `kstream`), and flags blocking `.Result` / `Async.RunSynchronously` boundaries.
- **Entrypoints:** Giraffe combinators (`choose`, `route`, `routef`, `GET`, `POST`), ASP.NET Minimal APIs in F#, `System.Net.HttpListener` (`Wallet.Adapter`), `Argu` CLI `IArgParserTemplate` unions, `Avalonia.FuncUI` / `Avalonia` windows, Fable `[<Import>]`/`[<Emit>]` JS boundaries, and MCP tool dispatch tables.

### 4.2 C# 15 Semantic Extractor (Roslyn `Microsoft.CodeAnalysis 5.12.0`)
- **Why Roslyn `5.12.0+` is Mandatory:** CanonFlow's `.NET 11` C# codebases (`CSharpAssay.Playground`) actively use **C# 15 native unions** (`public readonly union ExpenseState(Draft, Submitted, Approved, Paid, Rejected);`). Tree-sitter and older parsers choke on `union` declarations; Roslyn `5.12.0` exposes `ITypeSymbol.IsUnion` and its case types natively!
- **`IOperation` Semantic Walkers:**
  - **DI Graph Resolver:** Inspects `IServiceCollection` extension invocations (`AddScoped`, `AddSingleton`, `AddTransient`, `AddKeyedScoped`, `AddHostedService`, `AddHttpClient<TClient, TImpl>`) to bind interface symbols (`IExpenseStore`) to concrete adapter symbols (`PostgresExpenseStore`) so call-graph tracing never dead-ends at an interface!
  - **ASP.NET Core Route Tree Resolver:** Tracks `WebApplication` `MapGroup("/api")` prefixes composed with `MapGet`/`MapPost`/`MapPut`/`MapDelete`, auth policies (`RequireAuthorization`, custom authentication schemes), `MapOpenApi()`, and MVC `[Route]`/`[Http*]`, folding constant route templates via `SemanticModel.GetConstantValue`.
  - **Worker & Resilience Resolver:** Tracks `BackgroundService.ExecuteAsync` polling loops (`ExpenseGuard.Worker`), `Polly` `ResiliencePipeline` wrappers (`PollyAssay`), and `Channel<T>` in-process producer-consumer queues.

### 4.3 Deterministic 5-Store Extraction Matrix

| Store | Tier-1 `Exact` (Hydra Compiler Symbols) | Tier-2 `Declared` / `Inferred` (Native Drivers, SQL & Manifests) |
|---|---|---|
| **PostgreSQL** | `SqlHydra.Query` CEs (`select*`, `insert*`, `update*`, `delete*`, `OnConflictDoUpdate`) over `QuerySource<Schema.Table>` + `sqlhydra-*.toml` (`NpgsqlDataReader`). | `NpgsqlDataSource` / `NpgsqlCommand`, EF Core `DbSet<T>`, Dapper `QueryAsync`/`ExecuteAsync`: constant-folded SQL scanner extracting `FROM/JOIN/INTO/UPDATE` tables, **`outbox` pattern**, **`pg_advisory_xact_lock`**, `SET TRANSACTION READ ONLY`, **`pg_create_logical_replication_slot` (`test_decoding` / `pgoutput`)**, and Flyway `V*__*.sql` DDL. |
| **Valkey / Redis** | `NoSqlHydra.Adapters.Redis` (`get`, `set` w/ `Persistent\|ExpiresAfter`, `delete`, `hashGet/Set/Remove`, `range/append/appendBounded` streams, `pipeline`, `transaction`) over `NoSqlHydra.Keyspace<'Doc>`. | `StackExchange.Redis` `IDatabase.{StringGet/Set, Hash*, Stream*, ScriptEvaluate}` key-prefix templates, `PTTL` idempotency guards, and monotonic `as_of_lsn` cache checks. |
| **OpenSearch** | `NoSqlHydra.Adapters.OpenSearch` (`search index { ... }`, `put`, `replace`, `delete`, `bulkIndex`, `get`, `getVersioned`, `searchPage`, `terms`, `stats`) over `NoSqlHydra.Index<'Doc>` + `nosqlhydra` JSON mapping contracts; `HydraLattice` `OpenSearchHydra.esquery`. | `OpenSearch.Client` / raw `HttpClient` calls to `/_bulk`, `/_search`, `/_aliases` (atomic `v1 -> v2` alias cutovers in `SplitPulse` & `Hallmark`), and `?routing=` parent-child `join` indices (`TradePulse`). |
| **Apache Kafka** | `NoSqlHydra.Adapters.Kafka` (`Kafka.publish`, `Kafka.tombstone`, `Kafka.consume`, `Kafka.consumeWith` envelope decoder) over `NoSqlHydra.Topic<'Doc>`; `HydraLattice` `KafkaHydra.kstream`. | `Confluent.Kafka` `IProducer.ProduceAsync`, `IConsumer.Consume`, manual partition `Assign` + `QueryWatermarkOffsets` (classified explicitly as **Read-Only Diagnostic** vs **Offset-Committing Consumer Group** per `AGENTS.md`!). |
| **DuckDB & Columnar** | `SqlHydra.DuckDb` (`DuckDBDataReader` `sqlhydra-*.toml` + `QuerySource<Schema.Table>`); `HydraLattice` `DuckDbHydra.buildParquetNestingSql`. | `DuckDB.NET` commands, CLI `duckdb` batch invocations (`DuckDbEtl.fs`, `DuckDbRecon.fs`), `.sql` scripts (`read_parquet(...)`, `read_csv(...)`, `COPY (...) TO '...parquet'`), `GSTFlow.Rules.SqlInference` GBNF Parquet SQL router, and `NativeColumnarBatch` Arrow/Parquet SoA emitters. |

---

## 5. Deep Brainstorm: High-Leverage Capabilities Built for Humans

### 5.1 Automatic Cross-Service & Cross-Store Flow Stitching
Loupe unifies producers and consumers across process boundaries into continuous human-readable paths:
- **Outbox & WAL CDC Chains:** Recognizes both **Polling Outbox** (`API Tx inserts outbox -> Worker polls outbox -> External Gateway`) and **Logical WAL CDC** (`API Tx inserts PG table -> WAL slot -> WalCdcConnector publishes Kafka topic -> Projection Worker indexes OpenSearch & warms Valkey`).
- **Dual-Path Read/Write Separation (CQRS / Read Projections):** Visually separates the **System-of-Record Write Path** (solid `emphasis` lines into PostgreSQL) from **Derived Read/Search/Cache/Analytical Projections** (styled `messagebus` / `database` projection flows into Kafka, OpenSearch, Valkey, and DuckDB), matching `data-intensive-system-design` guidance!

### 5.2 Anti-Hairball Hierarchical Grouping Compiler
How does Loupe turn a 56-project solution (`AllSamples.slnx`) or a multi-service repo (`Hallmark`, `TradePulse`) into a clean 10-node L0 bird's-eye diagram?
1. **Tiered Boundary Partitioning:** Groups projects/modules first by explicit governance boundaries (`.fsassayrc`, `.csassay.json`, solution folders, domain prefixes like `ExpenseGuard.*` or `Vera.*`), then by `ArchitecturalRole` (`Entry Surfaces`, `Functional Core`, `Async Workers`, `5-Store Data Fabric`).
2. **Edge Bundling with Drilldown Expansion:** If 14 handlers in `TradePulse.Api` read/write 6 tables in `PostgreSQL (tradepulse.*)`, L0 shows **one clean connection** (`TradePulse.Api -> PostgreSQL [tradepulse: 6 tables]`) whose Semantic Passport lists the 6 tables and links directly to `schema-tradepulse.erd.html` and `flow-order-checkout.dataflow.html`!
3. **Automatic Layout & Crossover Repair:** Emits Archify `"layout": { "mode": "auto" }` (or topological lane-grid coordinates for 5-store pipelines: `Col 0: Clients/UI/CLI -> Col 1: APIs/Workers -> Col 2: Functional Cores -> Col 3: Authority DB/Outbox -> Col 4: Kafka Bus -> Col 5: OpenSearch / Valkey / DuckDB Projections`), then runs Archify's `finalize` layout & browser-check gates.

### 5.3 `HydraLattice` Cross-Store Semantic Drift Lens
Whenever data flows from `PostgreSQL -> Kafka -> OpenSearch` or `PostgreSQL -> DuckDB Parquet`, Loupe invokes `HydraLattice.Symphony.evaluateNoSqlProjection` to annotate the edge in the Semantic Passport:
- **`ExactFidelity`:** Types, nullability, and key constraints preserved end-to-end.
- **`Approximate (Weaker)` / `Conditional`:** E.g., Postgres `NUMERIC(18,4)` + `CHECK (amount >= 0)` projected to OpenSearch `scaled_float` or `double` where check constraints are database-owned — surfacing hidden precision/constraint boundaries before bugs happen!

### 5.4 Bidirectional `Sonde` Runtime Probe Integration
Static code shows what *can* run; `Sonde` proves what *did* reconcile across live/disposable stores:
- **Overlay Mode (`--sonde-receipt`):** Overlays `Sonde` `TraceV3` probe steps and fixed-point `sonde_delta` assertions onto Loupe's L0/L1 diagrams (e.g., highlighting the exact `Kafka -> OpenSearch` hop where a 1-cent reconciliation delta occurred).
- **Generator Mode (`loupe emit-sonde`):** Generates a read-only `sonde.md` + `sonde.toml` bundle from any statically traced cross-store L1 flow (respecting `AGENTS.md` read-only preflight rules and never joining consumer groups or committing Kafka offsets!).

### 5.5 `*Assay` Verification & Shape Boundary Lens
Without turning the architecture canvas into a noisy dashboard, Loupe imports:
- `.fsassayrc` / `.csassay.json` / `.tsassay.json` **Core vs. Shell** classifications: if a `FunctionalCore` module directly touches `Npgsql`, `HttpClient`, `DateTime.UtcNow`, or `Confluent.Kafka`, Loupe flags the illegal cross-boundary edge in **Boundary Rose (`security`)**!
- Raw `*Assay` authority receipts (`Pass | Fail | Inconclusive | ToolFailure`) and SARIF 2.1.0 reports via Archify's `modules/code-analysis/lib/external.mjs`, preserving exact non-authoritative / `Inconclusive` semantics without ever inflating an incomplete check into green.

### 5.6 PR & Commit Architectural Delta (`loupe diff`)
Runs `Loupe.Extract` on two Git trees (`base` and `head` locally — zero GitHub network calls!) and feeds the structural diff into Archify's `delta/architecture-delta.mjs` and `pr-pack.schema.json` merged-superset renderer:
- New endpoints, Kafka topics, tables, or DU states glow `added`.
- Changed payload schemas or cross-store fidelity shifts mark `modified` with `before` / `after` payload diffs inside the Semantic Passport!
- Deleted components/routes remain in place as `removed` ghosts so reviewers immediately grasp structural change.

---

## 6. How Loupe Extends Archify Cleanly (Minimal Fork Surface)

To maximize maintainability and keep upstream Archify upgrades painless:

| Archify Layer | Reuse Strategy in Loupe |
|---|---|
| `archify/schemas/*.schema.json` & `renderers/*` & `assets/template.html` | **100% Unmodified JSON Schema Target for L0/L1/L2/L4!** Loupe compiles `LoupeGraph` into valid `architecture`, `dataflow`, `sequence`, `workflow`, `lifecycle`, `erd`, `class`, `tree`, `explainer`, and `pr-pack` JSON documents and runs `finalize` (`validate` -> `deliver` -> `check` -> `browser-check`). |
| `archify/brand-marks/catalog.json` | **Already includes** `postgresql`, `redis`, `apache-kafka`, `opensearch`, `sqlite`, `docker`, `rust`, `typescript`, `python`, `dotnet` (`.NET` CC0 mark in `THIRD_PARTY_NOTICES.md`); extend locally with digest-pinned / Simple Icons vectors for **`csharp`**, **`fsharp`**, **`valkey`**, and **`duckdb`**. |
| `archify/modules/code-analysis/` (`raw-facts.schema.json`, `graphs/module.mjs`, `overlay/*`) | Add `"csharp"`, `"fsharp"`, and `"dotnet"` to `raw-facts.schema.json` `repository.language` enum + `callModel` (`"dotnet-semantic-v1"`), allowing `Loupe.Extract` to emit `raw-facts.json` directly into Archify's `buildGraph` -> `evaluateGraph` (+ `importExternal` SARIF 2.1.0!) -> `overlayHtml` (`repo.analysis.html` 2D/3D Atlas & Source Reader)! |
| Visual Theme (`DESIGN.md`) | Keep Archify's 4 presets (`classic`, `signal-flow`, `blueprint`, `editorial`) and optionally offer a `canonflow` token stylesheet derived from `/home/arun/Developer/CanonFlow-Engineering/canonflow-design/DESIGN.md` (`Inter` + `IBM Plex Mono`). |
| Licensing & Attribution | Retain `LICENSE` (Apache-2.0), `LICENSE-MIT`, `NOTICE`, and `THIRD_PARTY_NOTICES.md` verbatim for all reused Archify runtime/renderer files, with clear modification headers per Apache-2.0 Section 4(b). |

---

## 7. Quality & Estate Verification Gates for Loupe Itself

When implementing Loupe across milestones:
1. **F# Code (`Loupe.Core`, `Loupe.Extract.FSharp`, `Loupe.Deliver`, `Loupe.Cli`):** Governed by `.fsassayrc` (`Loupe.Core` in `CoreProjects`, adapters in `ShellProjects`) and verified with **`FsAssay`** (`check` / `verify` receipt retained alongside `dotnet build` and `Expecto`/`FsCheck` property tests).
2. **C# Roslyn Extractor (`Loupe.Extract.CSharp`):** Governed by `.csassay.json` and verified with **`CSharpAssay`**.
3. **Authored HTML/CSS/TS Extensions (if any custom viewer/theme templates are authored):** Verified through **`HTML5Assay chain`** (`html5assay -> typescriptassay -> javascriptassay -> steassay`) and **`TypeScriptAssay`**.
4. **Dogfood Acceptance Corpus:** Deterministic snapshot & property tests running `loupe map` against:
   - `GSTFlow.slnx`
   - `Vera.slnx`
   - `Hallmark.slnx` & `HydraLattice.slnx`
   - `TradePulse.slnx` / `SplitPulse.slnx` (all 5 stores!)
   - `CSharpAssay.Playground` (`ExpenseGuard`, `Inventory`, `Saga` with C# 15 native unions)
   - `FSharpAssay.Playground` (`Wallet`, `FintechWallet`)
