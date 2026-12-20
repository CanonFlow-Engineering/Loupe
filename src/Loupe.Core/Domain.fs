namespace Loupe.Core

open System

/// Epistemic certainty of an architectural fact or relationship.
/// Ordered from weakest to strongest deterministic static/runtime proof.
type EpistemicGrade =
    | Stubbed
    | Inferred
    | Declared
    | Exact
    | SondeVerified

module EpistemicGrade =
    let rank = function
        | Stubbed -> 0
        | Inferred -> 1
        | Declared -> 2
        | Exact -> 3
        | SondeVerified -> 4

    let label = function
        | Stubbed -> "stubbed"
        | Inferred -> "inferred"
        | Declared -> "declared"
        | Exact -> "exact"
        | SondeVerified -> "sonde-verified"

    /// Strongest of two independent observations of the same edge.
    let merge (a: EpistemicGrade) (b: EpistemicGrade) : EpistemicGrade =
        if rank a >= rank b then a else b

    /// Weakest link along a multi-hop path.
    let weakestAlongPath (a: EpistemicGrade) (b: EpistemicGrade) : EpistemicGrade =
        if rank a <= rank b then a else b

/// Cross-store schema projection fidelity inspired by HydraLattice Symphony.
type CrossStoreFidelity =
    | ExactFidelity
    | ConditionalFidelity of guardNote: string
    | ApproximateFidelity of driftNote: string
    | UnmappedRisk of riskNote: string

module CrossStoreFidelity =
    let badge = function
        | ExactFidelity -> "Exact Fidelity"
        | ConditionalFidelity note -> "Conditional (" + note + ")"
        | ApproximateFidelity note -> "Approximate (" + note + ")"
        | UnmappedRisk note -> "Drift Risk (" + note + ")"

type SourceLanguage =
    | FSharp
    | CSharp
    | TypeScript
    | Rust
    | Sql
    | PolyglotManifest

module SourceLanguage =
    let label = function
        | FSharp -> "F#"
        | CSharp -> "C#"
        | TypeScript -> "TypeScript"
        | Rust -> "Rust"
        | Sql -> "SQL"
        | PolyglotManifest -> "Manifest"

type ArchitecturalRole =
    | EntrySurface
    | FunctionalCore
    | ApplicationOrchestrator
    | PersistenceAdapter
    | MessagingAdapter
    | WorkerOrPipeline
    | DataStore
    | ExternalSystem
    | VerificationHarness

module ArchitecturalRole =
    let label = function
        | EntrySurface -> "Entry Surface"
        | FunctionalCore -> "Functional Core"
        | ApplicationOrchestrator -> "Application Service"
        | PersistenceAdapter -> "Persistence Adapter"
        | MessagingAdapter -> "Messaging / CDC Adapter"
        | WorkerOrPipeline -> "Worker / Batch Pipeline"
        | DataStore -> "Data Store"
        | ExternalSystem -> "External Integration"
        | VerificationHarness -> "Verification & Tests"

type StoreKind =
    | Postgres
    | Valkey
    | OpenSearch
    | Kafka
    | DuckDb
    | Sqlite
    | BlobOrFileStore

module StoreKind =
    let label = function
        | Postgres -> "PostgreSQL"
        | Valkey -> "Valkey / Redis"
        | OpenSearch -> "OpenSearch"
        | Kafka -> "Apache Kafka"
        | DuckDb -> "DuckDB / Parquet"
        | Sqlite -> "SQLite"
        | BlobOrFileStore -> "Artifact / File Store"

    /// Canonical Archify brand mark ID where supported by catalog.json.
    let archifyBrand = function
        | Postgres -> Some "postgresql"
        | Valkey -> Some "redis"
        | OpenSearch -> Some "opensearch"
        | Kafka -> Some "apache-kafka"
        | Sqlite -> Some "sqlite"
        | DuckDb -> None
        | BlobOrFileStore -> None

    /// Semantic Archify componentType for the data store.
    let archifyComponentType = function
        | Kafka -> "messagebus"
        | Postgres | Valkey | OpenSearch | DuckDb | Sqlite -> "database"
        | BlobOrFileStore -> "cloud"

type SourceSpan =
    { Path: string
      StartLine: int
      EndLine: int
      Label: string }

module SourceSpan =
    let normalize (repoRelativePath: string) (startLine: int) (endLine: int) (label: string) : SourceSpan =
        let cleanPath = repoRelativePath.Replace('\\', '/').TrimStart('/')
        let s = max 1 startLine
        let e = max s endLine
        let cleanLabel =
            let trimmed = label.Trim()
            if String.IsNullOrWhiteSpace trimmed then "Definition"
            elif trimmed.Length > 46 then trimmed.Substring(0, 46)
            else trimmed
        { Path = if String.IsNullOrWhiteSpace cleanPath then "unknown" else cleanPath
          StartLine = s
          EndLine = e
          Label = cleanLabel }

type ProjectFact =
    { Id: string
      Name: string
      RelativePath: string
      Language: SourceLanguage
      Role: ArchitecturalRole
      TargetFrameworks: string list
      ProjectReferences: string list
      PackageReferences: string list
      FileCount: int
      LinesOfCode: int
      BoundaryOrigin: string }

type EndpointKind =
    | HttpRoute of methodName: string * routeTemplate: string * authNote: string option
    | CliCommand of commandName: string
    | DesktopView of framework: string * viewName: string
    | WebSurface of framework: string * surfaceName: string
    | McpTool of toolName: string
    | BackgroundWorker of workerName: string
    | WorkflowStage of stageOrder: int * stageKind: string

type EndpointFact =
    { Id: string
      ProjectId: string
      OwnerSymbol: string
      Kind: EndpointKind
      Summary: string
      HandlerDependencies: string list
      Span: SourceSpan }

type UnionCaseFact =
    { Name: string
      Fields: (string * string) list }

type StateTransitionFact =
    { FromState: string
      ToState: string
      Trigger: string
      IsErrorOrGuard: bool
      Grade: EpistemicGrade
      Span: SourceSpan }

type DomainUnionKind =
    | FSharpDiscriminatedUnion
    | CSharpNativeUnion
    | ClosedRecordHierarchy
    | LifecycleEnum

type DomainTypeFact =
    { Id: string
      ProjectId: string
      FullName: string
      ShortName: string
      Kind: DomainUnionKind
      Cases: UnionCaseFact list
      Transitions: StateTransitionFact list
      SmartConstructors: string list
      Span: SourceSpan }

type ColumnKeyRole =
    | PrimaryKey
    | ForeignKey of targetTableDotColumn: string
    | PrimaryAndForeignKey of targetTableDotColumn: string
    | UniqueKey
    | OrdinaryColumn

type ColumnSchema =
    { Name: string
      DataType: string
      IsNullable: bool
      KeyRole: ColumnKeyRole
      CheckConstraint: string option }

type DataResourceDetail =
    | RelationalTable of schemaName: string * tableName: string * columns: ColumnSchema list * isOutbox: bool
    | ReplicationSlot of slotName: string * plugin: string
    | ValkeyKeyspace of keyPrefix: string * structureKind: string * ttlPolicy: string option
    | OpenSearchIndex of indexName: string * hasNested: bool * joinRelation: string option * aliasTarget: string option * fields: ColumnSchema list
    | KafkaTopic of topicName: string * envelopeFields: ColumnSchema list
    | DuckDbDataset of datasetName: string * formatKind: string * columns: ColumnSchema list
    | ArtifactBucket of storeName: string * description: string

type DataResourceFact =
    { Id: string
      Store: StoreKind
      DisplayName: string
      DomainTag: string
      Detail: DataResourceDetail
      Grade: EpistemicGrade
      Span: SourceSpan }

type DataOperationKind =
    | TableSelect
    | TableInsert
    | TableUpsert
    | TableUpdate
    | TableDelete
    | AcquireAdvisoryLock
    | ReadOnlyPreflight
    | AppendOutbox
    | PollOutbox
    | DrainWalSlot
    | PublishTopic
    | ConsumeTopic
    | CacheRead
    | CacheWrite
    | StreamRead
    | StreamAppend
    | IndexQuery
    | IndexWrite
    | IndexBulkWrite
    | AliasCutover
    | ParquetRead
    | ParquetWrite
    | BatchAnalyticsSql
    | BlobReadWrite

module DataOperationKind =
    let isWrite = function
        | TableSelect | ReadOnlyPreflight | PollOutbox | DrainWalSlot
        | ConsumeTopic | CacheRead | StreamRead | IndexQuery | ParquetRead -> false
        | TableInsert | TableUpsert | TableUpdate | TableDelete | AcquireAdvisoryLock
        | AppendOutbox | PublishTopic | CacheWrite | StreamAppend | IndexWrite
        | IndexBulkWrite | AliasCutover | ParquetWrite | BatchAnalyticsSql | BlobReadWrite -> true

    let shortVerb = function
        | TableSelect -> "SELECT"
        | TableInsert -> "INSERT"
        | TableUpsert -> "UPSERT"
        | TableUpdate -> "UPDATE"
        | TableDelete -> "DELETE"
        | AcquireAdvisoryLock -> "ADVISORY LOCK"
        | ReadOnlyPreflight -> "RO PREFLIGHT"
        | AppendOutbox -> "OUTBOX APPEND"
        | PollOutbox -> "OUTBOX POLL"
        | DrainWalSlot -> "WAL CDC"
        | PublishTopic -> "PUBLISH"
        | ConsumeTopic -> "CONSUME"
        | CacheRead -> "GET"
        | CacheWrite -> "SET"
        | StreamRead -> "XRANGE"
        | StreamAppend -> "XADD"
        | IndexQuery -> "SEARCH"
        | IndexWrite -> "INDEX DOC"
        | IndexBulkWrite -> "BULK INDEX"
        | AliasCutover -> "ALIAS CUTOVER"
        | ParquetRead -> "READ PARQUET"
        | ParquetWrite -> "WRITE PARQUET"
        | BatchAnalyticsSql -> "DUCKDB ETL"
        | BlobReadWrite -> "BLOB IO"

type DataAccessFact =
    { CallerProjectId: string
      CallerSymbol: string
      ResourceId: string
      Operation: DataOperationKind
      PayloadType: string option
      Grade: EpistemicGrade
      TransactionalNote: string option
      Span: SourceSpan }

type DiBindingFact =
    { ProjectId: string
      ServiceType: string
      ImplementationType: string
      Lifetime: string
      Span: SourceSpan }

type SymbolDependencyFact =
    { FromProjectId: string
      FromModuleOrType: string
      ToModuleOrType: string
      CallCount: int
      Span: SourceSpan }

type StubOrWarningFact =
    { ProjectId: string
      Symbol: string
      Kind: string
      Detail: string
      Span: SourceSpan }

type SourceFileFact =
    { Path: string
      ProjectId: string
      SourceText: string
      LinesOfCode: int
      Role: string }

type FileDependencyFact =
    { FromFile: string
      ToFile: string
      Specifier: string
      Line: int }

type FunctionMetricFact =
    { File: string
      Name: string
      QualName: string
      StartLine: int
      EndLine: int
      Complexity: int
      Nesting: int
      DeepestLine: int }

type GitRepoMetadata =
    { RootPath: string
      RemoteUrl: string option
      HeadRevision: string option
      CommittedPaths: Set<string> }

/// Raw extracted evidence across all languages and artifacts in a target workspace.
type WorkspaceFacts =
    { Title: string
      TargetPath: string
      Git: GitRepoMetadata option
      Projects: ProjectFact list
      Endpoints: EndpointFact list
      DomainTypes: DomainTypeFact list
      SmartConstructors: (string * string * SourceSpan) list
      DataResources: DataResourceFact list
      DataAccesses: DataAccessFact list
      DiBindings: DiBindingFact list
      SymbolDependencies: SymbolDependencyFact list
      ExternalCalls: (string * string * string * SourceSpan) list
      StubsAndWarnings: StubOrWarningFact list
      AssaySummaries: (string * string) list
      SourceFiles: SourceFileFact list
      FileDependencies: FileDependencyFact list
      FunctionMetrics: FunctionMetricFact list }
