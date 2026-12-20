namespace Loupe.Cli

open System
open System.IO
open Argu
open Loupe.Core
open Loupe.Extract.FSharp
open Loupe.Deliver

type MapArgs =
    | [<MainCommand; ExactlyOnce>] Target of path: string
    | [<Mandatory; AltCommandLine("-o")>] Out of directory: string
    | [<AltCommandLine("-t")>] Title of title: string
    | Archify_Cli of path: string

    interface IArgParserTemplate with
        member this.Usage =
            match this with
            | Target _ -> "Target .slnx, .sln, .fsproj, .csproj, or workspace directory to visualize."
            | Out _ -> "Output directory for the generated multi-zoom Loupe HTML atlas."
            | Title _ -> "Optional human-readable system title override."
            | Archify_Cli _ -> "Optional path to Archify bin/archify.mjs."

type FlowArgs =
    | [<MainCommand; ExactlyOnce>] Target of path: string
    | [<AltCommandLine("-e")>] Entry of pattern: string
    | [<Mandatory; AltCommandLine("-o")>] Out of html_path: string
    | Archify_Cli of path: string

    interface IArgParserTemplate with
        member this.Usage =
            match this with
            | Target _ -> "Target .slnx, .sln, .fsproj, .csproj, or workspace directory."
            | Entry _ -> "Optional route, CLI flag, MCP tool, or worker substring to slice (defaults to top entrypoint)."
            | Out _ -> "Output HTML file path for the generated call-slice sequence diagram."
            | Archify_Cli _ -> "Optional path to Archify bin/archify.mjs."

type DiffArgs =
    | [<Mandatory>] Base of path: string
    | [<Mandatory>] Head of path: string
    | [<Mandatory; AltCommandLine("-o")>] Out of html_path: string
    | Archify_Cli of path: string

    interface IArgParserTemplate with
        member this.Usage =
            match this with
            | Base _ -> "Base workspace/solution path for architectural comparison."
            | Head _ -> "Head workspace/solution path for architectural comparison."
            | Out _ -> "Output HTML file path for the merged-superset architecture delta."
            | Archify_Cli _ -> "Optional path to Archify bin/archify.mjs."

type DoctorArgs =
    | Archify_Cli of path: string

    interface IArgParserTemplate with
        member this.Usage =
            match this with
            | Archify_Cli _ -> "Optional path to Archify bin/archify.mjs."

type GalleryArgs =
    | [<MainCommand; ExactlyOnce>] Showcase_Dir of directory: string
    | Ui_Dir of directory: string

    interface IArgParserTemplate with
        member this.Usage =
            match this with
            | Showcase_Dir _ -> "Directory containing generated Loupe sub-atlases (each with loupe-atlas.json)."
            | Ui_Dir _ -> "Optional path to Loupe ui/ CSS template directory."

type CliArgs =
    | [<CliPrefix(CliPrefix.None)>] Map of ParseResults<MapArgs>
    | [<CliPrefix(CliPrefix.None)>] Flow of ParseResults<FlowArgs>
    | [<CliPrefix(CliPrefix.None)>] Diff of ParseResults<DiffArgs>
    | [<CliPrefix(CliPrefix.None)>] Gallery of ParseResults<GalleryArgs>
    | [<CliPrefix(CliPrefix.None)>] Doctor of ParseResults<DoctorArgs>

    interface IArgParserTemplate with
        member this.Usage =
            match this with
            | Map _ -> "Extract Typed AST + 5-store Hydra/SQL topology and deliver a multi-zoom interactive HTML atlas."
            | Flow _ -> "Trace a per-entrypoint call-slice Sequence diagram across DI, Functional Core, and data stores."
            | Diff _ -> "Compare two workspace snapshots and deliver an interactive Architecture Delta HTML."
            | Gallery _ -> "Build a unified CFF-Evidence Estate Cockpit index.html across multiple Loupe atlases."
            | Doctor _ -> "Verify .NET Typed AST extractors and Archify rendering runtime readiness."

module Program =

    let private runMap (results: ParseResults<MapArgs>) : int =
        let target = results.GetResult(MapArgs.Target)
        let outDir = results.GetResult(MapArgs.Out)
        let titleOpt = results.TryGetResult(MapArgs.Title)
        let archifyCli =
            results.TryGetResult(MapArgs.Archify_Cli)
            |> Option.defaultWith AtlasDelivery.resolveDefaultArchifyCli

        if not (File.Exists target || Directory.Exists target) then
            eprintfn "error: target path does not exist: %s" target
            2
        else
            let rawFacts = WorkspaceScanner.scanWorkspace target titleOpt
            let stitched = Stitcher.build rawFacts
            let plan = Grouping.buildAtlasPlan stitched
            let report = AtlasDelivery.deliverAtlas outDir archifyCli stitched plan

            printfn "Loupe Atlas: %s" report.Title
            printfn "  Projects: %d | Endpoints: %d | Domain Unions: %d | Data Resources: %d | Store Ops: %d | Cross-Store Hops: %d"
                report.ProjectCount
                report.EndpointCount
                report.DomainUnionCount
                report.DataResourceCount
                report.DataAccessCount
                report.CrossStoreLinkCount

            for art in report.Artifacts do
                let status = if art.Succeeded then "OK" else "FAIL"
                printfn "  [%s] %-12s -> %s (%s)" status art.Kind art.HtmlPath art.QualityUsed
                match art.Diagnostic with
                | Some d when not art.Succeeded -> eprintfn "       diagnostic: %s" d
                | _ -> ()

            printfn "  [OK] %-12s -> %s" "sonde-probe" report.SondeSkeletonPath
            printfn "  [OK] %-12s -> %s" "receipt" report.SummaryJsonPath

            if report.Artifacts |> List.forall _.Succeeded then 0 else 1

    let private runFlow (results: ParseResults<FlowArgs>) : int =
        let target = results.GetResult(FlowArgs.Target)
        let entryOpt = results.TryGetResult(FlowArgs.Entry)
        let outHtml = results.GetResult(FlowArgs.Out)
        let archifyCli =
            results.TryGetResult(FlowArgs.Archify_Cli)
            |> Option.defaultWith AtlasDelivery.resolveDefaultArchifyCli

        if not (File.Exists target || Directory.Exists target) then
            eprintfn "error: target path does not exist: %s" target
            2
        else
            let rawFacts = WorkspaceScanner.scanWorkspace target None
            let stitched = Stitcher.build rawFacts
            let sequences = Grouping.buildSequencePlans entryOpt stitched
            match List.tryHead sequences with
            | None ->
                eprintfn "error: no matching entrypoint found for pattern: %A" entryOpt
                1
            | Some seqPlan ->
                match AtlasDelivery.deliverSingleSequenceFlow rawFacts.Title seqPlan outHtml archifyCli with
                | Ok html ->
                    printfn "Loupe Call-Slice Sequence delivered: %s (%s)" html seqPlan.EntrySummary
                    0
                | Error err ->
                    eprintfn "Loupe flow delivery failed:\n%s" err
                    1

    let private runDiff (results: ParseResults<DiffArgs>) : int =
        let baseTarget = results.GetResult(DiffArgs.Base)
        let headTarget = results.GetResult(DiffArgs.Head)
        let outHtml = results.GetResult(DiffArgs.Out)
        let archifyCli =
            results.TryGetResult(DiffArgs.Archify_Cli)
            |> Option.defaultWith AtlasDelivery.resolveDefaultArchifyCli

        if not (File.Exists baseTarget || Directory.Exists baseTarget) then
            eprintfn "error: base path does not exist: %s" baseTarget
            2
        elif not (File.Exists headTarget || Directory.Exists headTarget) then
            eprintfn "error: head path does not exist: %s" headTarget
            2
        else
            let basePlan = WorkspaceScanner.scanWorkspace baseTarget None |> Stitcher.build |> Grouping.buildAtlasPlan
            let headPlan = WorkspaceScanner.scanWorkspace headTarget None |> Stitcher.build |> Grouping.buildAtlasPlan
            let baseJson = ArchifyEmitter.emitOverviewArchitectureJson None basePlan.Overview
            let headJson = ArchifyEmitter.emitOverviewArchitectureJson None headPlan.Overview
            match AtlasDelivery.deliverArchitectureDiff baseJson headJson outHtml archifyCli with
            | Ok html ->
                printfn "Loupe Architecture Delta delivered: %s" html
                0
            | Error err ->
                eprintfn "Loupe diff failed:\n%s" err
                1

    let private runDoctor (results: ParseResults<DoctorArgs>) : int =
        let archifyCli =
            results.TryGetResult(DoctorArgs.Archify_Cli)
            |> Option.defaultWith AtlasDelivery.resolveDefaultArchifyCli

        printfn "Loupe doctor (.NET Runtime %O)" Environment.Version
        match AtlasDelivery.checkArchifyDoctor archifyCli with
        | Ok msg ->
            printfn "%s" msg
            0
        | Error err ->
            eprintfn "Archify runtime check failed:\n%s" err
            1

    let private runGallery (results: ParseResults<GalleryArgs>) : int =
        let dir = results.GetResult(GalleryArgs.Showcase_Dir)
        let uiDir =
            results.TryGetResult(GalleryArgs.Ui_Dir)
            |> Option.defaultWith (fun () ->
                Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "ui")))
        match AtlasDelivery.deliverGallery dir uiDir with
        | Ok indexHtml ->
            printfn "Loupe Estate Cockpit delivered: %s" indexHtml
            0
        | Error err ->
            eprintfn "Loupe gallery failed: %s" err
            1

    [<EntryPoint>]
    let main argv =
        let parser = ArgumentParser.Create<CliArgs>(programName = "loupe")
        try
            if argv.Length = 0 || argv |> Array.exists (fun a -> a = "--help" || a = "-h") && argv.Length = 1 then
                printfn "%s" (parser.PrintUsage())
                0
            else
                let parsed = parser.ParseCommandLine(inputs = argv, raiseOnUsage = true)
                match parsed.GetSubCommand() with
                | Map mapArgs -> runMap mapArgs
                | Flow flowArgs -> runFlow flowArgs
                | Diff diffArgs -> runDiff diffArgs
                | Gallery galArgs -> runGallery galArgs
                | Doctor docArgs -> runDoctor docArgs
        with
        | :? ArguParseException as ex ->
            if ex.ErrorCode = ErrorCode.HelpText then
                printfn "%s" ex.Message
                0
            else
                eprintfn "%s" ex.Message
                64
        | ex ->
            eprintfn "loupe fatal error: %s" ex.Message
            3
