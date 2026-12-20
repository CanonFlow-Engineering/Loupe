# Loupe (`loupe`)

**Precision multi-zoom architecture, domain, and polyglot data-flow visualizer for humans across C#, F#, PostgreSQL, Valkey, OpenSearch, Apache Kafka, and DuckDB.**

Loupe combines the human-centric **"Evidence Console"** visual soul and standalone HTML/SVG delivery infrastructure of [Archify](../archify) (Apache-2.0) with **compiler-grade Typed AST extraction** (`FSharp.Compiler.Service` + Roslyn `Microsoft.CodeAnalysis`) and the **CanonFlow typed ecosystem** (`SqlHydra`, `NoSqlHydra`, `HydraLattice`, `Sonde`, `FsAssay`, `CsAssay`, `Hallmark`, `Waymark`, `canonflow-design`).

Point `loupe` at **any CanonFlow codebase or multi-service estate** — `GSTFlow`, `VERA`, `Hallmark`, `TradePulse` / `SplitPulse`, `CSharpAssay.Playground`, `FSharpAssay.Playground`, or any arbitrary `.slnx` / `.sln` / project directory — and it deterministically compiles a **grouped, navigable, zero-server HTML atlas** from a 30-second bird's-eye overview down to exact revision-pinned source lines.

---

## 1. Why Loupe Exists

Existing diagramming and code-analysis tools fail humans in one of two ways:

1. **LLM / Mermaid Hand-Authoring Drift:** An agent greps text and guesses an architecture diagram. Edges look plausible, omit subtle transactional outboxes or cache guards, and drift from real compiler symbols.
2. **AST Hairball Dumps:** Static dependency tools dump 400 flat class/module nodes onto one canvas with zero business grouping, zero cross-language stitching, and zero visibility into where **PostgreSQL, Valkey, OpenSearch, Kafka, and DuckDB** connect the system.

Even upstream [Archify](../archify) stops short for CanonFlow:
- Its `modules/code-analysis` supports `ts | py | java | go | rust | c | cpp` — **zero C#, zero F#, and strictly one language per run**.
- Its code analyzer only extracts lexical file imports and local calls; all 10 native diagram types (`architecture`, `dataflow`, `sequence`, `workflow`, `lifecycle`, `erd`, `class`, `tree`, `timeline`, `waterfall`) still require manual JSON authoring.

**Loupe closes that gap completely.** Because CanonFlow applications express domain states with **F# 11 Discriminated Unions** and **C# 15 native `union` types**, separate **Functional Core vs. Imperative Shell** (`Shape`), and access all five primary data stores through typed **`SqlHydra`** and **`NoSqlHydra`** contracts (or inspectable `Npgsql` / `Confluent.Kafka` / `DuckDB` / `OpenSearch` / `Redis` adapters), Loupe extracts **real system architecture, end-to-end business flows, state machines, and storage schemas directly from the compiler's typed symbol graph**.

---

## 2. End-to-End Bird's-Eye Overview of Loupe

```text
┌──────────────────────────────────────────────────────────────────────────────────────────┐
│ 1. INPUT TARGETS (Single Project, .slnx/.sln, Multi-Repo Workspace, or Git Base..Head)   │
│    GSTFlow · VERA · Hallmark · TradePulse/SplitPulse · CsAssay/FsAssay Playgrounds       │
└───────────────────────────────────────────┬──────────────────────────────────────────────┘
                                            ▼
┌──────────────────────────────────────────────────────────────────────────────────────────┐
│ 2. POLYGLOT TYPED EXTRACTORS (Loupe.Extract — .NET 11 Functional Core + Compiler Shells) │
│  • F# 11 TAST (FCS 43.13.404 + Ionide.ProjInfo): DUs, CEs, Functions, Modules, Attributes│
│  • C# 15 Semantic Graph (Roslyn 5.12.0 IOperation): Native Unions, DI, Minimal APIs, EF  │
│  • 5-Store Hydra & Native Adapters:                                                      │
│      PostgreSQL (SqlHydra.Query, Npgsql SQL/Outbox/AdvisoryLock/WAL CDC, Flyway DDL)     │
│      Valkey     (NoSqlHydra.Redis Keyspace/Hash/Stream/Pipeline/TTL, StackExchange.Redis)│
│      OpenSearch (NoSqlHydra.OpenSearch Index/Mappings/Queries, _aliases cutover, joins)  │
│      Kafka      (NoSqlHydra.Kafka Topic/publish/consumeWith, Confluent.Kafka)            │
│      DuckDB     (SqlHydra.DuckDb, batch .sql, read_parquet / COPY Parquet, Columnar SoA) │
│  • Ecosystem Bridges: HydraLattice (Fidelity) · Sonde (OKF v3) · Hallmark · *Assay SARIF │
└───────────────────────────────────────────┬──────────────────────────────────────────────┘
                                            ▼
┌──────────────────────────────────────────────────────────────────────────────────────────┐
│ 3. CANONICAL SYSTEM GRAPH & MULTI-ZOOM COMPILER (Loupe.Core — FsAssay Shape Verified)    │
│  • Cross-Language & Cross-Service Linker (Topic/Table/Outbox/Keyspace/Index/OpenAPI)     │
│  • Epistemic Provenance Grading: Exact (Compiler) | Declared (Config/DDL) |              │
│                                  Inferred (SQL/String) | SondeVerified (Runtime Probe)   │
│  • Cognitive-Budget Grouping & Hierarchical Clusterer (6–15 nodes per human canvas)      │
│  • HydraLattice Symphony Evaluator (LineageGrade & Cross-Store Schema Drift Detection)   │
└───────────────────────────────────────────┬──────────────────────────────────────────────┘
                                            ▼
┌──────────────────────────────────────────────────────────────────────────────────────────┐
│ 4. ARCHIFY RENDERING, DRILLDOWN & EVIDENCE CONSOLE INFRASTRUCTURE (Reused + Extended)    │
│  • L0 Grouped Bird's-Eye Map        -> overview.architecture.html (+ Drilldown Links)    │
│  • L1 End-to-End Business Flows     -> flow-<name>.{dataflow,sequence,workflow}.html     │
│  • L2 Domain States & Store Schemas -> <domain>.lifecycle.html · <store>.erd.html        │
│  • L3 Polyglot Code Health & Shape  -> repo.analysis.html (2D/3D Atlas + Assay SARIF)    │
│  • L4 Executive Explainer & Delta   -> index.explainer.html · pr-delta.html · story.svg  │
└──────────────────────────────────────────────────────────────────────────────────────────┘
```

---

## 3. The 5-Level Human Zoom Ladder ("Google Maps for Code & Data")

Instead of dumping an unreadable graph, Loupe compiles a **same-directory linked HTML atlas** using Archify's native `drilldowns`, `parentHref`, **Semantic Passport**, **Verified Source Beacons (`SRC n`)**, and **Upstream / Downstream Reachability**:

| Zoom Level | Human Question Answered | Generated Archify Artifact(s) | What the Reader Sees |
|---|---|---|---|
| **L0: Grouped Bird's-Eye System Map** | *"What are the major parts of this system, how are they grouped, and which databases/topics connect them?"* | `overview.architecture.html` | 6–15 grouped nodes inside clean boundaries (**Entry Surfaces**, **Functional Cores**, **Workers & Pipelines**, **5-Store Data Fabric**: Postgres, Valkey, Kafka, OpenSearch, DuckDB with brand badges). Click any node for `Upstream`/`Downstream` hops or double-click to drill down. |
| **L1: End-to-End Business & Data Flows** | *"What actually happens step-by-step when an invoice arrives, a wallet is debited, or a CDC event fires?"* | `flow-<slug>.dataflow.html`<br>`flow-<slug>.sequence.html`<br>`flow-<slug>.workflow.html` | Auto-traced from every entrypoint (HTTP route, Giraffe handler, CLI verb, Worker loop, Kafka consumer, Hallmark manifest). Distinguishes sync calls, ACID transactions, advisory locks, outbox writes, async Kafka hops, Valkey hot-cache reads, OpenSearch bulk indexing, and DuckDB Parquet sinks. Inspecting an edge opens the exact F#/C#/JSON payload contract in the Semantic Passport. |
| **L2: Domain Anatomy, State Machines & Schemas** | *"What states can an entity be in, what transitions are legal, and what do the physical tables/indices look like?"* | `state-<du>.lifecycle.html`<br>`schema-<db>.erd.html`<br>`domain-<mod>.class.html` | **DU-to-Lifecycle:** F# DUs & C# 15 `public readonly union` state types + reducer functions compiled into `lifecycle` diagrams.<br>**Hydra-to-ERD:** Domain-tagged table-first `erd` diagrams with PK/FK/UK roles from `SqlHydra`, Flyway `.sql`, and `NoSqlHydra` contracts, annotated with `HydraLattice` cross-store fidelity warnings. |
| **L3: Code Health, Shape Purity & Assay Workbench** | *"Where are the coupling cycles, complexity hotspots, Core-vs-Shell violations, and Assay verification findings?"* | `analysis/repo.analysis.html` | Archify's two-column Code Analysis Workbench + 2D/3D Atlas powered by unified C#+F# `raw-facts.json` & `module-graph.json`. Shows `.fsassayrc` / `.csassay.json` `Core` vs `Shell` leaks, cycle evidence with 9-line code excerpts, imported `*Assay` SARIF 2.1.0 findings, and copyable AI refactoring tasks. |
| **L4: Executive Explainer, Guided Story & PR Delta** | *"Give me a 1-page briefing for a human reviewer, or show me structurally what changed in this branch."* | `index.explainer.html`<br>`delta.architecture.html`<br>`tour.story.html` / `.svg` | One-page structured **Explainer** (conclusion first + key paths + risks + embedded diagrams), **PR Architecture Delta** (`added | modified | removed | unchanged` ghost nodes across Git revisions), and optional finite **Story** walkthroughs. |

---

## 4. How Loupe Visualizes Real CanonFlow Systems Out of the Box

| Target Workload | What Loupe Extracts & Renders Automatically |
|---|---|
| **`GSTFlow`** (`/home/arun/Developer/CanonFlowFoundation/GSTFlow`) | **L0 Bird's-Eye:** "Offline Trinity" grouping — shared `GSTFlow.Core` + `GSTFlow.Rules` + `GSTFlow.Emit` functional kernel fanning out to **NativeAOT CLI**, **Avalonia Desktop UI**, and **Fable/React Web Playground**, plus `SqlInference` GBNF -> DuckDB/Parquet boundary.<br>**L1 Flows:** `RawInvoice -> GSTIN Mod-36 -> PlaceOfSupply (IGST vs CGST+SGST) -> VerdictEnvelope -> SoA Columnar / Markdown / CSV`.<br>**L2 Lifecycles:** `RuleOutcome`, `SupplyType`, `InferenceMode`, and explicit `NotImplemented` stub markers (`QrDecoder`, `CffPackager`) flagged honestly so no reader mistakes a stub for a live path. |
| **5-Store GST / Escrow Labs** (`TradePulse` & `SplitPulse` in `/home/arun/Developer/CanonLabs`) | **L0 Bird's-Eye:** Full 5-store topology connecting ASP.NET Core F# APIs -> **PostgreSQL 18.7 (`SqlHydra.Query`)** -> PG Logical WAL CDC -> **Kafka 4.3 (`NoSqlHydra.Kafka`)** -> **DuckDB 2.0 (`etl.sql` / `nostro_recon.sql` Parquet)** + **OpenSearch 3.9 (`NoSqlHydra.OpenSearch` + `_aliases` `v1->v2` cutover)** + **Valkey 8.1 (`NoSqlHydra.Redis` LSN-guarded hot credit & `PTTL` idempotency)**.<br>**L1/L2:** `HydraLattice` fidelity badges across PG -> Kafka -> OpenSearch/DuckDB + overlaid `Sonde` runtime reconciliation probes! |
| **`VERA`** (`/home/arun/Developer/CanonFlow-VERA`) | **L0 Bird's-Eye:** Pure `Vera.Domain` functional core + `Vera.Cli` + Track A `Vera.Storage.Postgres` (`vera.*` stream/event/outbox tables & `ArtifactStorePort`) + `cement-ops-a2ui` TypeScript `@a2ui/lit` workbench + target OpenSearch/DuckDB/FalkorDB read projections.<br>**L2 Lifecycles:** `CaseWorkflow` transitions (`create -> registerSource -> propose -> review -> evaluateGates -> admit -> recall` with `CurrentEvidence` vs `EvidenceSuperseded`). |
| **`Hallmark` (`hm`)** (`/home/arun/Developer/CanonFlow-Hallmark`) | **L0 Bird's-Eye:** Polyglot **Rust CLI (`hallmark`)** <-> **F# Lifecycle Engine (`Hallmark.Cli.dll` + `Hallmark.Runtime`)** + MCP server + ECDSA P-256 bundle signer + `Hallmark.Playground` 12 polyglot deployment lanes (C#, F#, PG/Flyway, DuckDB, Kafka+OpenSearch `stream-index`, Valkey/Saleor).<br>**L1 Workflows:** 6-stage `Build -> Install -> Configure -> Migrate -> Verify -> Release` DAGs and Gate B multi-owner Assay admission reducer. |
| **`CSharpAssay.Playground`** (`AllSamples.slnx`, 56 `.NET 11` C# 15 projects) | Parses **C# 15 `public readonly union`** natively via Roslyn `5.12.0`. Visualizes multi-project apps like **`ExpenseGuard`** (Minimal API + `X-ExpenseGuard-Key` auth + PG advisory locks/hash-chained audit/outbox + `ExpenseGuard.Worker` + `ReceiptBlobStore` + optional OpenAI `HttpClient`), **`Inventory`** (Minimal API + `/openapi/v1.json` + PG outbox), and **`Saga`** (C# 15 native-union cross-border payment reducer + dual SQLite recovery journals), with `.csassay.*.json` Core/Shell boundaries. |
| **`FSharpAssay.Playground`** (`38` `.NET 11` F# 11 projects) | Visualizes **`Wallet`** (`Wallet.Domain` pure DU -> `Wallet.Adapter` raw `Npgsql` advisory lock + `wallets/operations/outbox` ACID tx + `HttpListener` `POST /debit`), **`FintechWallet`** (Giraffe route tree), and all 24 enterprise domain cores (`AirlineCore`, `BankingCore`, `TradingCore`, etc.) alongside `.fsassayrc` Core vs. Shell partitions. |

---

## 5. CLI Commands (`loupe`)

```bash
# 1. Full grouped multi-zoom atlas (L0 overview + L1 dataflow & sequence slices + L2 ERDs/lifecycles + L3 2D/3D workbench + L4 explainer + Sonde probe)
loupe map /path/to/repo-or-slnx --title "TradePulse" --out artifacts/showcase/tradepulse

# 2. Focused per-entrypoint call-slice Sequence trace across DI, Functional Core, Authority Store & Async Projections
loupe flow /path/to/repo-or-slnx --entry "/api/claims" --out artifacts/claims-slice.html

# 3. Structural Architecture Delta across two workspace/revision snapshots (added / modified / removed ghost nodes)
loupe diff --base /path/to/base-worktree --head /path/to/head-worktree --out artifacts/pr-delta.html

# 4. Build the unified CFF-Evidence Estate Cockpit across multiple generated Loupe atlases
loupe gallery artifacts/showcase --ui-dir ui

# 5. Verify .NET 11 Typed-AST extractors and Archify Node renderer readiness
loupe doctor
```

---

## 6. Companion Specifications in This Directory

- **[ARCHITECTURE.md](ARCHITECTURE.md)** — Deep technical design: Canonical `LoupeGraph` IR, F# FCS & C# 15 Roslyn extractors, 5-store data-edge rules, epistemic grading, anti-hairball grouping algorithm, Archify reuse & extension boundaries, and verification pipeline.
- **[CF-SOURCE-LEVERAGE.md](CF-SOURCE-LEVERAGE.md)** — Concrete source-code reuse matrix across the CanonFlow estate (exact repositories, `.fs`/`.cs`/`.mjs` files, functions, types, and pinned versions).
- **[info.md](info.md)** — Original seed brief.

## Explore a local gallery

Use the .NET SDK in `global.json` and the Archify renderer named by
`LOUPE_ARCHIFY_CLI`. Keep the viewer files, receipts and diagrams together.
Use trusted local atlases only. Generated diagrams can run scripts and expose
source paths and excerpts.

```sh
dotnet build Loupe.slnx -c Release
dotnet src/Loupe.Cli/bin/Release/net11.0/loupe.dll doctor
dotnet src/Loupe.Cli/bin/Release/net11.0/loupe.dll map Loupe.slnx --out artifacts/showcase/loupe
dotnet src/Loupe.Cli/bin/Release/net11.0/loupe.dll gallery artifacts/showcase --ui-dir ui
```

Open `artifacts/showcase/index.html` locally. A single system opens its first
available diagram, with the architecture map first. Multiple systems open a
comparison of project, endpoint and resource counts. The bars scale to the
largest visible count. Counts describe each entire matching system.
Select a system to open its first matching view.

- Filter by project, store, source path or view. Use the arrows to step
  through matching views. Clear filters to recover the full list.
- Select **Evidence** for the selected system. Choose a resource to see
  its direct incoming and outgoing links. Follow a named neighbor to move
  one hop. Grades come from the receipt. Inferred links need confirmation.
- Select **Compare** to pin the current catalog document. Open a second
  view. The panes stack on narrow screens. **Focus** hides the catalog.
  Use **Show systems** to return. Escape also works in the outer viewer.
- **Export snapshot** saves the matching catalog entries and selection as
  preview JSON. Internal diagram navigation, pan and zoom belong to the
  embedded renderer. They are outside the snapshot and the pinned copy.

The viewer uses static FCS and Roslyn facts and the recorded Hydra store
metadata. It makes no database queries. Regenerate after changing a source
or a receipt. The viewer lists successful HTML artifacts that exist on disk.
Legacy receipts without an artifact list use filename discovery. Without
JavaScript, use the catalog links to load diagrams directly.

### Verify the viewer

Run `dotnet test --solution Loupe.slnx -c Release` and then `npm test`.
The JavaScript tests use Node 20 and the existing UXAssay Playwright
installation with Chromium. Set `UXASSAY_ROOT` to its local checkout if
needed. No web server or runtime package installation is required.

Use `eng/Loupe.FSharp.slnx` for FsAssay and `Loupe.slnx` for CSharpAssay.
The former lists every F# project. The mixed solution also includes the
Roslyn extractor, which needs CSharpAssay for compiler evidence.
Run JavaScriptAssay with `.jsassay.json`, the HTML5Assay chain with
`cff-web-strict` against `ui` and the generated index, and UXAssay with
`.uxassay.json`. Keep the static and offline browser verdicts separate.

The viewer keeps the CFF Evidence 1.0.0 light and dark roles and maps
them to the CanonFlow design baseline at
`3b1c3d10363a46cbb3c717f3bf798c4f608d1631`. Automated journeys cover
the preview. Release signoff still requires the empirical studies in
the UX policy.
