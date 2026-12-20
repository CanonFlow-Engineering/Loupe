namespace Loupe.Core

open System
open System.Text.RegularExpressions

/// Pure deterministic SQL, DDL, DML, PostgreSQL WAL/Outbox/AdvisoryLock, and DuckDB Parquet parser.
module SqlParser =

    type ParsedSqlEvidence =
        { CreatedTables: (string * string * ColumnSchema list * bool) list
          TableOps: (string * string * DataOperationKind * string option) list
          ReplicationSlots: (string * string) list
          ParquetDatasets: (string * DataOperationKind) list }

    let emptyEvidence =
        { CreatedTables = []
          TableOps = []
          ReplicationSlots = []
          ParquetDatasets = [] }

    let private createTableRegex =
        Regex(
            @"CREATE\s+TABLE\s+(?:IF\s+NOT\s+EXISTS\s+)?(?:([a-zA-Z_][a-zA-Z0-9_]*)\.)?([a-zA-Z_][a-zA-Z0-9_]*)\s*\(([\s\S]*?)\)\s*;",
            RegexOptions.IgnoreCase ||| RegexOptions.Compiled
        )

    let private insertRegex =
        Regex(
            @"INSERT\s+INTO\s+(?:([a-zA-Z_][a-zA-Z0-9_]*)\.)?([a-zA-Z_][a-zA-Z0-9_]*)",
            RegexOptions.IgnoreCase ||| RegexOptions.Compiled
        )

    let private updateRegex =
        Regex(
            @"UPDATE\s+(?:([a-zA-Z_][a-zA-Z0-9_]*)\.)?([a-zA-Z_][a-zA-Z0-9_]*)\s+SET\b",
            RegexOptions.IgnoreCase ||| RegexOptions.Compiled
        )

    let private deleteRegex =
        Regex(
            @"DELETE\s+FROM\s+(?:([a-zA-Z_][a-zA-Z0-9_]*)\.)?([a-zA-Z_][a-zA-Z0-9_]*)",
            RegexOptions.IgnoreCase ||| RegexOptions.Compiled
        )

    let private selectFromJoinRegex =
        Regex(
            @"\b(?:FROM|JOIN)\s+(?:([a-zA-Z_][a-zA-Z0-9_]*)\.)?([a-zA-Z_][a-zA-Z0-9_]*)\b",
            RegexOptions.IgnoreCase ||| RegexOptions.Compiled
        )

    let private createSlotRegex =
        Regex(
            @"pg_create_logical_replication_slot\s*\(\s*'([^']+)'\s*,\s*'([^']+)'",
            RegexOptions.IgnoreCase ||| RegexOptions.Compiled
        )

    let private readSlotRegex =
        Regex(
            @"pg_logical_slot_(?:get|peek)_changes\s*\(\s*'([^']+)'",
            RegexOptions.IgnoreCase ||| RegexOptions.Compiled
        )

    let private readParquetRegex =
        Regex(
            @"read_parquet\s*\(\s*'([^']+)'",
            RegexOptions.IgnoreCase ||| RegexOptions.Compiled
        )

    let private copyParquetRegex =
        Regex(
            @"COPY\b[\s\S]*?\bTO\s+'([^']+\.parquet)'",
            RegexOptions.IgnoreCase ||| RegexOptions.Compiled
        )

    let private sqlKeywordsToIgnore =
        Set.ofList
            [ "select"; "where"; "values"; "set"; "dual"; "unnest"; "json_each"
              "jsonb_each"; "pg_class"; "pg_namespace"; "pg_replication_slots"
              "information_schema"; "pg_catalog"; "pg_logical_slot_get_changes"
              "pg_logical_slot_peek_changes"; "pg_create_logical_replication_slot"
              "read_parquet"; "read_json"; "read_json_auto"
              "read_csv"; "read_csv_auto"; "stdin"; "stdout"; "lateral"
              "and"; "or"; "on"; "as"; "in"; "by"; "is"; "not"; "null"
              "case"; "when"; "then"; "else"; "end"; "exists"; "postgresql"; "indices"; "capture" ]

    let private splitTopLevelCommas (body: string) : string list =
        let chars = body.ToCharArray()
        let step (depth: int, current: char list, acc: string list) (ch: char) =
            match ch with
            | '(' -> (depth + 1, ch :: current, acc)
            | ')' -> (max 0 (depth - 1), ch :: current, acc)
            | ',' when depth = 0 ->
                let item = String(current |> List.rev |> List.toArray).Trim()
                (0, [], if String.IsNullOrWhiteSpace item then acc else item :: acc)
            | _ -> (depth, ch :: current, acc)

        let (_, lastChars, items) = chars |> Array.fold step (0, [], [])
        let finalItem = String(lastChars |> List.rev |> List.toArray).Trim()
        let all = if String.IsNullOrWhiteSpace finalItem then items else finalItem :: items
        List.rev all

    let private fkRefRegex =
        Regex(
            @"REFERENCES\s+(?:[a-zA-Z_][a-zA-Z0-9_]*\.)?([a-zA-Z_][a-zA-Z0-9_]*)\s*\(\s*([a-zA-Z_][a-zA-Z0-9_]*)\s*\)",
            RegexOptions.IgnoreCase ||| RegexOptions.Compiled
        )

    let private tablePkRegex =
        Regex(
            @"PRIMARY\s+KEY\s*\(([^)]+)\)",
            RegexOptions.IgnoreCase ||| RegexOptions.Compiled
        )

    let private checkRegex =
        Regex(
            @"CHECK\s*\(([^)]+)\)",
            RegexOptions.IgnoreCase ||| RegexOptions.Compiled
        )

    let private parseColumns (ddlBody: string) : ColumnSchema list =
        let clauses = splitTopLevelCommas ddlBody
        let tablePkCols =
            clauses
            |> List.collect (fun clause ->
                let trimmed = clause.Trim()
                if trimmed.StartsWith("PRIMARY", StringComparison.OrdinalIgnoreCase)
                   || trimmed.StartsWith("CONSTRAINT", StringComparison.OrdinalIgnoreCase) then
                    let m = tablePkRegex.Match(trimmed)
                    if m.Success then
                        m.Groups.[1].Value.Split(',')
                        |> Array.map (fun s -> s.Trim().ToLowerInvariant())
                        |> Array.toList
                    else []
                else [])
            |> Set.ofList

        clauses
        |> List.choose (fun clause ->
            let trimmed = clause.Trim()
            let upper = trimmed.ToUpperInvariant()
            if String.IsNullOrWhiteSpace trimmed
               || upper.StartsWith("PRIMARY ")
               || upper.StartsWith("FOREIGN ")
               || upper.StartsWith("UNIQUE ")
               || upper.StartsWith("CHECK ")
               || upper.StartsWith("CHECK(")
               || upper.StartsWith("CONSTRAINT ") then
                None
            else
                let tokens =
                    trimmed.Split([| ' '; '\t'; '\r'; '\n' |], StringSplitOptions.RemoveEmptyEntries)
                if tokens.Length < 2 then
                    None
                else
                    let colName = tokens.[0].Trim('"')
                    let colType = tokens.[1].ToLowerInvariant()
                    let isPk =
                        upper.Contains("PRIMARY KEY")
                        || tablePkCols.Contains(colName.ToLowerInvariant())
                    let fkMatch = fkRefRegex.Match(trimmed)
                    let keyRole =
                        match isPk, fkMatch.Success with
                        | true, true ->
                            PrimaryAndForeignKey(
                                fkMatch.Groups.[1].Value.ToLowerInvariant()
                                + "."
                                + fkMatch.Groups.[2].Value.ToLowerInvariant()
                            )
                        | true, false -> PrimaryKey
                        | false, true ->
                            ForeignKey(
                                fkMatch.Groups.[1].Value.ToLowerInvariant()
                                + "."
                                + fkMatch.Groups.[2].Value.ToLowerInvariant()
                            )
                        | false, false ->
                            if upper.Contains("UNIQUE") then UniqueKey else OrdinaryColumn

                    let isNullable = not (isPk || upper.Contains("NOT NULL"))
                    let checkOpt =
                        let cm = checkRegex.Match(trimmed)
                        if cm.Success then Some(cm.Groups.[1].Value.Trim()) else None

                    Some
                        { Name = colName
                          DataType = colType
                          IsNullable = isNullable
                          KeyRole = keyRole
                          CheckConstraint = checkOpt })

    let private isOutboxTableName (tableName: string) =
        let lower = tableName.ToLowerInvariant()
        lower = "outbox" || lower.EndsWith("_outbox") || lower.StartsWith("outbox_")

    let private cleanDatasetName (raw: string) : string =
        let norm = raw.Replace('\\', '/')
        let stripped = norm.Replace("__OUT_DIR__/", "").Replace("__INPUT_CDC_JSON__", "cdc_window.json")
        if stripped.Contains("/") then stripped.Split('/') |> Array.last else stripped

    let parseSqlText (defaultSchema: string) (sql: string) : ParsedSqlEvidence =
        if String.IsNullOrWhiteSpace sql
           || sql.Contains("```")
           || sql.TrimStart().StartsWith("# ") then
            emptyEvidence
        else
            let upper = sql.ToUpperInvariant()
            let hasOnConflict = upper.Contains("ON CONFLICT")
            let hasAdvisoryLock = upper.Contains("PG_ADVISORY_XACT_LOCK") || upper.Contains("PG_ADVISORY_LOCK")
            let hasReadOnlyCheck =
                upper.Contains("TRANSACTION_READ_ONLY") || upper.Contains("SET TRANSACTION READ ONLY")
            let txNote =
                if hasAdvisoryLock then Some "pg_advisory_xact_lock"
                elif hasReadOnlyCheck then Some "read-only authority check"
                elif hasOnConflict then Some "idempotent ON CONFLICT"
                else None

            let created =
                [ for m in createTableRegex.Matches(sql) do
                      let schema =
                          if String.IsNullOrWhiteSpace m.Groups.[1].Value then defaultSchema
                          else m.Groups.[1].Value.ToLowerInvariant()
                      let table = m.Groups.[2].Value.ToLowerInvariant()
                      let cols = parseColumns m.Groups.[3].Value
                      yield (schema, table, cols, isOutboxTableName table) ]

            let createdNames =
                created |> List.map (fun (s, t, _, _) -> (s, t)) |> Set.ofList

            let cteAliases =
                [ for m in Regex.Matches(sql, @"\b(?:WITH|,)\s+([a-zA-Z_][a-zA-Z0-9_]*)\s+AS\s*\(", RegexOptions.IgnoreCase) do
                      yield m.Groups.[1].Value.ToLowerInvariant() ]
                |> Set.ofList

            let validTable (t: string) =
                let low = t.ToLowerInvariant()
                low.Length >= 2
                && not (sqlKeywordsToIgnore.Contains low)
                && not (cteAliases.Contains low)

            let inserts =
                [ for m in insertRegex.Matches(sql) do
                      let s =
                          if String.IsNullOrWhiteSpace m.Groups.[1].Value then defaultSchema
                          else m.Groups.[1].Value.ToLowerInvariant()
                      let t = m.Groups.[2].Value.ToLowerInvariant()
                      if validTable t then
                          let op =
                              if isOutboxTableName t then AppendOutbox
                              elif hasOnConflict then TableUpsert
                              else TableInsert
                          yield (s, t, op, txNote) ]

            let updates =
                [ for m in updateRegex.Matches(sql) do
                      let s =
                          if String.IsNullOrWhiteSpace m.Groups.[1].Value then defaultSchema
                          else m.Groups.[1].Value.ToLowerInvariant()
                      let t = m.Groups.[2].Value.ToLowerInvariant()
                      if validTable t then
                          yield (s, t, TableUpdate, txNote) ]

            let deletes =
                [ for m in deleteRegex.Matches(sql) do
                      let s =
                          if String.IsNullOrWhiteSpace m.Groups.[1].Value then defaultSchema
                          else m.Groups.[1].Value.ToLowerInvariant()
                      let t = m.Groups.[2].Value.ToLowerInvariant()
                      if validTable t then
                          yield (s, t, TableDelete, txNote) ]

            let selects =
                [ for m in selectFromJoinRegex.Matches(sql) do
                      let s =
                          if String.IsNullOrWhiteSpace m.Groups.[1].Value then defaultSchema
                          else m.Groups.[1].Value.ToLowerInvariant()
                      let t = m.Groups.[2].Value.ToLowerInvariant()
                      if validTable t && not (createdNames.Contains(s, t) && not (upper.Contains("SELECT "))) then
                          let op = if isOutboxTableName t then PollOutbox else TableSelect
                          yield (s, t, op, txNote) ]

            let specialOps =
                [ if hasAdvisoryLock then
                      yield (defaultSchema, "advisory_locks", AcquireAdvisoryLock, Some "pg_advisory_xact_lock")
                  if hasReadOnlyCheck then
                      yield (defaultSchema, "session_guard", ReadOnlyPreflight, Some "transaction_read_only") ]

            let slots =
                [ for m in createSlotRegex.Matches(sql) do
                      yield (m.Groups.[1].Value, m.Groups.[2].Value)
                  for m in readSlotRegex.Matches(sql) do
                      yield (m.Groups.[1].Value, "logical_cdc") ]
                |> List.distinctBy fst

            let parquets =
                [ for m in readParquetRegex.Matches(sql) do
                      yield (cleanDatasetName m.Groups.[1].Value, ParquetRead)
                  for m in copyParquetRegex.Matches(sql) do
                      yield (cleanDatasetName m.Groups.[1].Value, ParquetWrite) ]
                |> List.distinct

            { CreatedTables = created
              TableOps = (inserts @ updates @ deletes @ selects @ specialOps) |> List.distinct
              ReplicationSlots = slots
              ParquetDatasets = parquets }
