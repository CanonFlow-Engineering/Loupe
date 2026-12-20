# Loupe: CanonFlow Estate Source-Code Leverage Matrix

This document inventories every concrete source-code asset across the local CanonFlow estate (`/home/arun/Developer/*`) that **Loupe** can directly reuse, port, or invoke — eliminating months of boilerplate and giving Loupe compiler-proven visibility that no generic AST-grep or Mermaid tool can match.

---

## 1. Visual Soul, Renderers & Code-Analysis Workbench — `archify`

- **Local Root:** `/home/arun/Developer/CanonFlow-Engineering/archify` (Apache-2.0 + historical MIT; retain `LICENSE`, `LICENSE-MIT`, `NOTICE`, `THIRD_PARTY_NOTICES.md`)
- **Prior Local Trial:** `/home/arun/Developer/CanonFlow-Engineering/.archify/architecture-hydralattice-20261124-075700/candidate.json`

| Source File / Module | What It Already Implements | How Loupe Leverages It |
|---|---|---|
| `archify/assets/template.html` & `archify/renderers/{architecture,dataflow,sequence,workflow,lifecycle,erd,class,tree,timeline,waterfall,shared}/*` | All 10 validated SVG diagram compilers, automatic & grid layouts, Semantic Passport, `SRC n` Verified Source Beacons, `Upstream`/`Downstream` reachability hops, Route/Reach Share Cards, dark/light/signal-flow/blueprint/editorial presets, and same-folder `drilldowns`/`parentHref` navigation. | **Direct Reuse (Zero Rewrite):** `Loupe.Core` emits schema-valid JSON IR for L0 (`architecture`), L1 (`dataflow`, `sequence`, `workflow`), and L2 (`lifecycle`, `erd`, `class`, `tree`) diagrams. |
| `archify/bin/{archify.mjs,finalize.mjs,visual-check.mjs,export-svg.mjs}` | Atomic 4-gate delivery pipeline: standalone Ajv 2020-12 schema validation -> HTML delivery -> strict provenance check -> real Chromium `browser-check` overlap/clipping verification + dual-theme SVG export. | **Direct CLI / Node Bridge:** `Loupe.Deliver` invokes `finalize.mjs` and `export-svg.mjs` so every auto-generated Loupe diagram passes showcase geometry and browser checks. |
| `archify/explainer/{parse.mjs,render.mjs,diagrams.mjs,charts.mjs,reader.js,reader.css}` | One-page structured engineering **Explainer** compiler with conclusion-first layout, cards, tables, charts, and embedded interactive diagrams. | **Direct Reuse for L4 Executive Briefings:** Auto-generates `index.explainer.html` summarizing entrypoints, 5-store data lineage, domain invariants, and Assay posture. |
| `archify/delta/architecture-delta.mjs` & `archify/pr/*` (`schemas/pr-pack.schema.json`) | Structural diff & merged-superset ghost rendering (`change: "added" \| "modified" \| "removed" \| "unchanged"`) plus before/after `payload` diffs in Semantic Passport. | **Direct Reuse for `loupe diff base..head`:** Diff two Typed-AST `LoupeGraph` snapshots across local Git/Forgejo commits into interactive PR architecture review packs! |
| `archify/story/*` (`schemas/story-choreography.schema.json`) | Guided multi-step camera/focus choreography, interactive stage player, dual-theme SVG, and 1080p WebM/MP4 export. | **Direct Reuse for Guided Onboarding Tours:** Auto-choreographs step-by-step walkthroughs along critical L1 business flows (e.g., GST invoice -> verdict -> DuckDB). |
| `archify/modules/code-analysis/lib/{analysis.mjs,external.mjs,review.mjs,task.mjs}` & `overlay/{page.mjs,inject.mjs,client/*}` | `raw-facts.json` -> `module-graph.json` -> `findings.json` -> `repo.analysis.html` (split-screen Architecture + Source Excerpt Reader + 2D/3D `three.js` Atlas + copyable AI refactoring tasks + **verified SARIF 2.1.0 external importer** in `lib/external.mjs` + `import/sarif.mjs`). | **Extend `raw-facts.schema.json` with `"csharp" \| "fsharp" \| "dotnet"`:** `Loupe.Extract` emits `raw-facts.json` and feeds `*Assay` SARIF 2.1.0 reports directly into `importExternal` with SHA-256 file-byte binding! |
| `archify/brand-marks/catalog.json` & `renderers/shared/generated-brand-marks.mjs` | Built-in neutral-plate SVG brand marks already covering `postgresql`, `redis`, `apache-kafka`, `opensearch`, `sqlite`, `docker`, `rust`, `typescript`, `python`, `.NET`. | **Reuse + Add 4 Marks:** Add `fsharp`, `csharp`, `valkey`, and `duckdb` vector badges under the same neutral-plate contract. |

---

## 2. F# 11 Typed AST & Project Graph — `FSharpAssay` & `FSharpAssay.Playground`

- **Local Roots:**
  - `/home/arun/Developer/CanonFlow-Assay/FSharpAssay` (active multi-TFM `net10.0;net11.0` repo; supersedes `FSharpAssay-Refresh`)
  - `/home/arun/Developer/CanonFlow-Assay/FSharpAssay.Playground` (`.NET 11.0.100`, F# 11)
- **Pinned Packages (`Directory.Packages.props`):** `FSharp.Compiler.Service 43.13.404`, `Ionide.ProjInfo.FCS 0.76.0`, `FSharp.Core 10.1.404`

| Source File | Reusable Types & Functions | Direct Leverage in Loupe |
|---|---|---|
| `FSharpAssay/FsAssay.Runner/ProjectSystem.fs` | `ProjectSystem.discoverProjectPaths` (`.fsproj`, `.sln`, `.slnx` `XDocument` `<Project Path="...">`), `Ionide.ProjInfo.Init.init`, `WorkspaceLoader.Create`, `FCS.mapToFSharpProjectOptions`. | Drop-in `.slnx`/`.sln`/`.fsproj` loader for `Loupe.Extract.FSharp`, including multi-TFM selection. |
| `FSharpAssay/FsAssay.Runner/Orchestrator.fs` | `FSharpChecker.Create(keepAssemblyContents = true)`, `ParseAndCheckProject`, plus single-file/script `.fsx` `GetProjectOptionsFromScript` fallback (`TRUSTED_PLATFORM_ASSEMBLIES`). | Exposes full typed `FSharpImplementationFileContents` across entire F# solutions and standalone `.fsx` scripts. |
| `FSharpAssay/FsAssay.Analyzers/Graph.fs` | `Graph.buildGraph`, exhaustive `FSharpExprPatterns` walker (`extractDependencies`), `ModuleGraph`, `Layer` classification, `detectCycles` (DFS), `checkLayerViolations`. | Foundation of Loupe's F# typed expression & call-graph walker — extend `extractDependencies` to emit typed call edges, Hydra data-store edges, and DU state transitions! |
| `FSharpAssay/FsAssay.Analyzers/{Visitor.fs,AstContext.fs,Catalogue.fs}` | `isExternalIoType`, `EffectfulMethods`, `AstContext.getCompExprRanges` (`async`, `task`, `seq`, custom CEs), HTTP route & `[<Authorize>]` attribute inspection. | Directly identifies imperative effect boundaries, HTTP endpoints, and computation-expression pipelines. |
| `FSharpAssay/FsAssay.Analyzers/{BoundaryPolicy.fs,Suppression.fs}` | `.fsassayrc` parser (`CoreProjects`, `ShellProjects`, `CoreNamespaces`, `ShellNamespaces`), `BoundaryPolicy.classify -> Scope.Core \| Scope.Shell \| Scope.Default`, `[<Profile(...)>]` attributes. | Auto-colors and groups **Functional Core vs. Imperative Shell** strata in L0/L3 diagrams and highlights Core -> Shell boundary leaks! |
| `FSharpAssay/FsAssay.CanonFlow.Plugin/Analyzer.fs` | `checkResults.GetAllSymbolUsesOfFile()` boundary-mapper inspection (`inputType -> outputContainsTypes`). | Detects DTO <-> Domain boundary translation functions (`SN-ADAPTER`) for L1 dataflow views. |
| `FSharpAssay/FsAssay.Runner/{Authority.fs,Output.fs,GitHistory.fs}` | `AuthorityReceipt` (`fsassay-authority-receipt/1.1.0`), canonical SARIF 2.1.0 emitter, atomic file staging (`Output.publish`), Git HEAD/tree/dirty identity checks. | Reusable receipt reader, Git provenance stamper, and atomic artifact publisher. |
| `FSharpAssay.Playground/eng/Playground.Tooling` | TAST cyclomatic complexity, CRAP score, and AST clone detection over `FSharp.Compiler.Service 43.13.404`. | Supplies function-level complexity metrics directly into Loupe's L3 `raw-facts.json` (`symbols[].complexity`)! |

---

## 3. C# 15 Semantic Graph & Native Union Support — `CSharpAssay` & `CSharpAssay.Playground`

- **Local Roots:**
  - `/home/arun/Developer/CanonFlow-Assay/CSharpAssay`
  - `/home/arun/Developer/CanonFlow-Assay/CSharpAssay.Playground`
- **Pinned Packages (`Directory.Packages.props`):** `Microsoft.CodeAnalysis.CSharp.Workspaces 5.12.0`, `Microsoft.CodeAnalysis.Workspaces.MSBuild 5.12.0`, `Microsoft.Build 18.10.1`, `Microsoft.Build.Locator 1.9.1`

| Source File | Reusable Types & Functions | Direct Leverage in Loupe |
|---|---|---|
| `CSharpAssay/src/CsAssay.Workspaces/WorkspaceLoader.cs` | `MSBuildLocator` setup, `.csproj`/`.sln`/`.slnx` multi-TFM loader returning `ImmutableArray<WorkspaceCompilation>` (`CSharpCompilation`, `ProjectReferences`, `DocumentPaths`). | Drop-in MSBuild/Roslyn compilation loader for `Loupe.Extract.CSharp`; joins seamlessly with F# project references in mixed `.slnx` solutions. |
| `CSharpAssay/src/CsAssay.SdkAdapter/MetadataIdentity.cs` | `GetFullMetadataName(this ISymbol)` (`ConditionalWeakTable`-cached canonical CLR metadata name), `IsTaskLike`, `IsTaskAwaiter`. | **Cross-Language Join Key:** Produces the exact CLR metadata symbol string needed to link C# callers to F# callees (and vice versa) across projects! |
| `CSharpAssay/src/CsAssay.SdkAdapter/UnionCapabilities.cs` & `Analyzers/FunctionalPolicyRules.cs` | Probes and inspects **C# 15 native unions (`ITypeSymbol.IsUnion`, `LanguageVersion.CSharp15`)** as well as closed `abstract record` hierarchies (`Representations.ClosedTypes`). | Lets Loupe extract C# 15 `public readonly union ExpenseState(...)` and closed record hierarchies into L2 `lifecycle` and `class` diagrams without parser failures! |
| `CSharpAssay/src/CsAssay.Analyzers/CoreEffectRules.cs` | Pre-indexed `ImmutableDictionary<ISymbol, string>(SymbolEqualityComparer.Default)` via `compilation.GetTypesByMetadataName(...)` + `IOperation` actions (`Invocation`, `PropertyReference`, `ObjectCreation`). | **Exact Blueprint for C# Stack Extractors:** Add symbol descriptors for `IServiceCollection` DI methods, `EndpointRouteBuilderExtensions.Map*`, `DbContext`/`DbSet<T>`, `NpgsqlCommand`, `SqlMapper` (Dapper), `IProducer`/`IConsumer` (Kafka), `IDatabase` (Valkey/Redis), and `IOpenSearchClient`. |
| `CSharpAssay/src/CsAssay.Domain/Policy.cs` | `.csassay.json` `BoundaryPolicy` (`CoreProjects`, `ShellProjects`, `CoreNamespaces`, `ShellNamespaces`). | Unified Core-vs-Shell classification alongside `.fsassayrc` and `.tsassay.json`. |
| `CSharpAssay.Playground/eng/Assay.Tooling` | Roslyn complexity/CRAP/clone metrics analyzer. | Feeds C# method complexity & nesting metrics directly into L3 `raw-facts.json`. |

---

## 4. 100% Deterministic 5-Store Data Contracts — `SqlHydra`, `NoSqlHydra` & `HydraLattice`

### 4.1 `SqlHydra` (`/home/arun/Developer/ArunNotFound/SqlHydra`)
- **`src/SqlHydra.Cli/TomlConfigParser.fs` (`Tomlyn`):** Parse `sqlhydra-*.toml` to map generated namespaces directly to database engine (`NpgsqlDataReader` = PostgreSQL, `DuckDBDataReader` = DuckDB, `OracleDataReader` = Oracle, `SqliteDataReader` = SQLite) and schema filters!
- **`src/SqlHydra.Cli/SchemaGenerator.fs` & `src/SqlHydra.DuckDb/DuckDbSchemaProvider.fs`:** Generated F# modules follow a deterministic layout (`namespace <Ns>` -> `module <DbSchema>` -> record `type <Table>` with `[<ProviderDbType("...")>]` fields + `let <Table> = table<<Table>>` returning `QuerySource<Schema.Table>`). Walking these `FSharpEntity` declarations gives Loupe a **complete typed ERD without needing a live DB connection**!
- **`src/SqlHydra.Query/{SelectBuilders.fs,InsertBuilders.fs,UpdateBuilders.fs,DeleteBuilders.fs,OnConflict.fs,QueryIR.fs}`:** Matching `FSharpExprPatterns.Call` against `Select*Builder`, `Insert*Builder` (+ `OnConflictDoUpdate`/`DoNothing`), `Update*Builder`, and `Delete*Builder` type arguments resolves **exact table READ, JOIN, INSERT, UPSERT, UPDATE, and DELETE edges** at compile time.

### 4.2 `NoSqlHydra` (`/home/arun/Developer/CanonFlow-Engineering/nosqlhydra`)
- **`src/NoSqlHydra.Cli/Generation.fs` & JSON Contracts (`examples/*.json`):** One offline JSON contract declares `"index"` (OpenSearch), `"keyPrefix"` (Valkey/Redis), `"topic"` (Kafka), `"required"`, and `"mappings.properties"`.
- **Generated Symbols (`module Generated.<Contract>`):**
  - `NoSqlHydra.Topic<'Doc>` (`let topic = NoSqlHydra.Topic "hydra.events.v1"`)
  - `NoSqlHydra.Keyspace<'Doc>` (`let keys = NoSqlHydra.Keyspace "events:v1"`)
  - `NoSqlHydra.Index<'Doc>` (`let index = NoSqlHydra.Index "hydra-events"`)
  - Typed field lenses (`module Fields`, `module Ranges`) and `type Document` (`[<JsonPropertyName>]`).
- **Adapter Call-Site Signatures (`src/NoSqlHydra.Query/*` & `src/NoSqlHydra.Kafka/*`):**
  - **OpenSearch:** `Builders.search`, `OpenSearch.{search, searchPage, get, getVersioned, terms, stats, put, replace, delete, bulkIndex}`.
  - **Valkey / Redis:** `Redis.{get, set, delete, hashGet, hashSet, hashRemove, range, append, appendBounded, deleteEntry, pipeline, transaction}` (including `Persistent | ExpiresAfter` TTL union cases and `Command<'doc>` batch union cases).
  - **Apache Kafka:** `Kafka.{producer, publish, tombstone, consume, consumeWith}`.

### 4.3 `HydraLattice` (`/home/arun/Developer/CanonFlow-Hallmark/HydraLattice`)
- **`src/Lattice.fs`:** Pure F# `ConstraintLattice` (`NotNull`, `PrimaryKey`, `Unique`, `IntRange`, `MaxLength`, `InSet`, `CheckOpaque`) with De Morgan NNF & interval intersection.
- **`src/Symphony.fs`:** `LineageGrade` (`Opaque > Declared > Exact`), `Fidelity` (`ExactFidelity | Conditional | Approximate | DatabaseOwned | Unsupported`), `SemanticDriftStatus`, and `evaluateNoSqlProjection`.
- **`src/HydraProviders.fs`:** `PostgresHydra`, `DuckDbHydra` (Parquet nesting SQL), `OpenSearchHydra` (`esquery` CE + mapping fidelity classifier), and `KafkaHydra` (`kstream` CE + stream contract verifier).
- **Direct Reuse:** Reference/embed `HydraLattice.Core` inside `Loupe.Core` to compute **automatic schema-drift & fidelity badges** on every cross-store edge (`Postgres -> Kafka -> OpenSearch` / `Postgres -> DuckDB`)!

---

## 5. Runtime Probes, Contracts, Governance, Design & Verification Neighbors

| Project & Path | Concrete Source Files to Reuse / Bridge | Capability Unlocked in Loupe |
|---|---|---|
| **`Sonde`**<br>`/home/arun/Developer/CanonFlow-Engineering/sonde` | • `src/HydraTypes.fs`: `ProviderKind` (`Postgres \| Sqlite \| DuckDb \| OpenSearch \| Kafka \| Redis \| Http \| Grpc \| CustomCli`), **`HydraTypeMap.inspectOpenApiOrJsonSchema`** (pure F# `System.Text.Json` OpenAPI v3 / JSON Schema `#/...` `$ref` resolver -> routes + typed columns!).<br>• `src/TraceV3.fs`: Typed `CheckedTrace` cross-store probe DAG.<br>• `src/McpServer.fs`: Pure F# stdio JSON-RPC 2.0 MCP server template. | 1. **Zero-dependency OpenAPI 3.x & JSON Schema parser** in pure F# (`inspectOpenApiOrJsonSchema`).<br>2. **Overlay live/frozen `sonde.md` probe verdicts** onto static architecture maps.<br>3. **`loupe emit-sonde`**: generate read-only `sonde.md` reconciliation skeletons from discovered flows.<br>4. Drop-in stdio `Loupe.Mcp` server scaffold. |
| **`Waymark`**<br>`/home/arun/Developer/CanonFlow-Engineering/waymark` | • `src/Waymark.Core/Routes.fs` & `src/Waymark.Cli/Scan.fs` (`Markdig` AST + Git-commit tree blob & SHA-256 JSON-pointer verifier). | Guarantees every `sources[]` (`file:line..end_line`), linked `docs/spec/*.md` anchor, and Assay receipt pointer embedded in a Loupe artifact exists in the pinned Git commit! |
| **`Hallmark`** & **`CanonForge`**<br>`/home/arun/Developer/CanonFlow-Hallmark/Hallmark`<br>`/home/arun/Developer/CanonFlow-Engineering/canonforge` | • `Hallmark/src/{Planning.fs,Admission.fs}` & `runtime/Wire.fs` (`schema/workflow-v1.schema.json`: 6-stage `Build -> Install -> Configure -> Migrate -> Verify -> Release` DAG + `postgres-migrate` / `compose-up` / `http` operations + Gate B Assay reducer). | Lets Loupe parse `Hallmark` deployment workflows directly into **L0 Deployment Topology** and **L1 Release Lifecycle (`workflow`)** diagrams! |
| **`canonflow-design`**<br>`/home/arun/Developer/CanonFlow-Engineering/canonflow-design` | • `DESIGN.md` (v0.1.0 DTCG light/dark tokens + `canonflow-blue`, `teal`, `plum`, `graphite` presets), `reference/fonts/` (local packaged `Inter` + `IBM Plex Mono`), `.build/reference/reference.css`. | Gives Loupe an authentic **CanonFlow Design Preset** (offline packaged `Inter` + `IBM Plex Mono` & semantic tokens) alongside Archify's built-in presets. |
| **`DART`**<br>`/home/arun/Developer/CanonFlow-Engineering/DART` | • `src/Dart.Core/A2UiSurface.fs` (pure F# A2UI v1.0 acyclic DAG validator & stream emitter) + Unix-socket CLI <-> desktop live-reload bridge. | Optional declarative **A2UI v1.0** surface output so Loupe maps/cards can embed natively inside CanonFlow A2UI workbenches (`DART`, `VERA` workbenches). |
| **`ContractAssay` & DB Assays**<br>`/home/arun/Developer/CanonFlow-Assay/{ContractAssay,PostgresAssay,DuckDBAssay,OpenSearchAssay,DhallAssay}` | • `portfolio-assay-receipt/1` JSON receipts + OpenAPI directional compatibility evidence (`ContractAssay`) + engine snapshot/migration receipts (`PostgresAssay` PG 18.7, `DuckDBAssay` 2.0, `OpenSearchAssay` 3.9). | Populates **Semantic Passport Proof Badges** on API & datastore nodes with real verified engine/contract receipts (`Pass \| Fail \| Inconclusive \| ToolFailure`). |
| **`HTML5Assay` & `UXAssay`**<br>`/home/arun/Developer/CanonFlow-Assay/{HTML5Assay,UXAssay}` | • `html5assay chain` (`html5assay -> typescriptassay -> javascriptassay -> steassay`) + `UXAssay` 8-state & cognitive-budget contracts. | Mandatory verification pipeline ensuring Loupe's authored HTML/CSS/TS viewer extensions meet WCAG 2.2 AA structural checks, token contrast, and controlled technical English. |
| **`auto-ontology`**<br>`/home/arun/Developer/auto-ontology` | • `auto_ontology/semantic/{deterministic.py,fk_suggester.py}` (deterministic naming/type FK candidate scoring & junction-table detection patterns). | Inspires deterministic F# algorithms in `Loupe.Core` to highlight **implicit cross-service join keys & bridge tables** (e.g. `order_id` / `gstin` / `case_id` linking Postgres tables to Kafka keys, Valkey prefixes, OpenSearch routing keys, and Parquet columns) as `[Inferred]` lineage edges! |

---

## 6. Summary: What We Write New vs. What We Get Almost Free

| Layer | Reused from CanonFlow + Archify (~80% of Total Surface) | Authored Fresh in `Loupe` (~20% Focused Glue & Intelligence) |
|---|---|---|
| **Compiler Frontends** | `FsAssay` (`ProjectSystem.fs`, `Orchestrator.fs`, `Graph.fs`, `BoundaryPolicy.fs`) + `CsAssay` (`WorkspaceLoader.cs`, `MetadataIdentity.cs`, `UnionCapabilities.cs`, `IOperation` harness) | Unified mixed-solution `LoupeGraph` symbol linker + C# DI / Minimal API / EF / Dapper / Kafka / Valkey / OpenSearch `IOperation` descriptors + F# Hydra / Giraffe / DU-reducer visitors |
| **5-Store Data & Schema Intelligence** | `SqlHydra` (`TomlConfigParser`, generated schema convention, CE types), `NoSqlHydra` (JSON contract schema + `Topic`/`Keyspace`/`Index` symbols), `HydraLattice` (`Symphony` fidelity), `Sonde.Core` (`inspectOpenApiOrJsonSchema`, `TraceV3`) | Cross-process producer/consumer & Outbox/CDC stitcher + constant-folded SQL (`Npgsql` / Flyway / DuckDB `read_parquet`) extractor + implicit cross-store key matcher |
| **Grouping & Diagram Projection** | Archify's 10 diagram JSON schemas, Explainer schema, PR delta engine, and `code-analysis` `raw-facts` / `module-graph` / SARIF importer | Anti-hairball hierarchical domain clusterer (L0 -> L1 -> L2 -> L3 -> L4 multi-HTML drilldown planner), DU-to-`lifecycle` projector, and Hydra-to-`erd` domain-grid projector |
| **HTML/SVG Rendering & Verification** | Archify's entire `template.html`, `renderers/*`, `finalize.mjs`, `browser-check.mjs`, `export-svg.mjs`, `overlay/*` 2D/3D Atlas, `canonflow-design` tokens, `Waymark` link checks, `FsAssay` / `CsAssay` / `HTML5Assay` | Thin `Loupe.Deliver` Node runner, `csharp`/`fsharp`/`dotnet` enum entry in `raw-facts.schema.json`, 4 vector brand marks (`fsharp`, `csharp`, `valkey`, `duckdb`), and `Loupe.Cli` (`Argu`) |
