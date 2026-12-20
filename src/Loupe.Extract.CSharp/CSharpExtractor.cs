using System.Collections.Immutable;
using System.Text.Json;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using Microsoft.FSharp.Collections;
using Microsoft.FSharp.Core;

namespace Loupe.Extract.CSharp;

public sealed record CSharpProjectExtraction(
    Loupe.Core.ProjectFact Project,
    ImmutableArray<Loupe.Core.EndpointFact> Endpoints,
    ImmutableArray<Loupe.Core.DomainTypeFact> DomainTypes,
    ImmutableArray<Tuple<string, string, Loupe.Core.SourceSpan>> SmartConstructors,
    ImmutableArray<Loupe.Core.DataResourceFact> DataResources,
    ImmutableArray<Loupe.Core.DataAccessFact> DataAccesses,
    ImmutableArray<Loupe.Core.DiBindingFact> DiBindings,
    ImmutableArray<Loupe.Core.SymbolDependencyFact> SymbolDependencies,
    ImmutableArray<Tuple<string, string, string, Loupe.Core.SourceSpan>> ExternalCalls,
    ImmutableArray<Loupe.Core.StubOrWarningFact> StubsAndWarnings,
    ImmutableArray<Loupe.Core.SourceFileFact> SourceFiles,
    ImmutableArray<Loupe.Core.FileDependencyFact> FileDependencies,
    ImmutableArray<Loupe.Core.FunctionMetricFact> FunctionMetrics);

public static class CSharpExtractor
{
#pragma warning disable RSEXPERIMENTAL006
    private static bool IsNativeUnion(ITypeSymbol symbol) => symbol.IsUnion;
#pragma warning restore RSEXPERIMENTAL006

    private static readonly Lazy<ImmutableArray<MetadataReference>> PlatformReferences =
        new(BuildPlatformReferences);

    private static ImmutableArray<MetadataReference> BuildPlatformReferences()
    {
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") is string tpa)
        {
            foreach (var entry in tpa.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                if (File.Exists(entry))
                {
                    paths.Add(entry);
                }
            }
        }

        // Also include installed Microsoft.AspNetCore.App shared framework DLLs if present alongside CoreCLR
        var coreDir = Path.GetDirectoryName(typeof(object).Assembly.Location);
        if (!string.IsNullOrEmpty(coreDir))
        {
            var sharedRoot = Directory.GetParent(coreDir)?.Parent?.FullName;
            if (!string.IsNullOrEmpty(sharedRoot))
            {
                var aspNetDir = Path.Combine(sharedRoot, "Microsoft.AspNetCore.App");
                if (Directory.Exists(aspNetDir))
                {
                    var latestVersionDir = Directory.GetDirectories(aspNetDir)
                        .OrderByDescending(d => d, StringComparer.Ordinal)
                        .FirstOrDefault();
                    if (!string.IsNullOrEmpty(latestVersionDir))
                    {
                        foreach (var dll in Directory.GetFiles(latestVersionDir, "*.dll"))
                        {
                            var fileName = Path.GetFileName(dll);
                            if (!paths.Any(p => string.Equals(Path.GetFileName(p), fileName, StringComparison.OrdinalIgnoreCase)))
                            {
                                paths.Add(dll);
                            }
                        }
                    }
                }
            }
        }

        return paths
            .OrderBy(p => p, StringComparer.Ordinal)
            .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p))
            .ToImmutableArray();
    }

    private static ImmutableArray<MetadataReference> ResolveNuGetAssetReferences(string csprojPath)
    {
        var projDir = Path.GetDirectoryName(csprojPath) ?? ".";
        var assetsPath = Path.Combine(projDir, "obj", "project.assets.json");
        if (!File.Exists(assetsPath))
        {
            return ImmutableArray<MetadataReference>.Empty;
        }

        var userHome = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var nugetRoot = Path.Combine(userHome, ".nuget", "packages");
        if (!Directory.Exists(nugetRoot))
        {
            return ImmutableArray<MetadataReference>.Empty;
        }

        var refs = new List<MetadataReference>();
        var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllBytes(assetsPath));
            if (!doc.RootElement.TryGetProperty("targets", out var targetsObj))
            {
                return ImmutableArray<MetadataReference>.Empty;
            }

            foreach (var tfmProp in targetsObj.EnumerateObject())
            {
                foreach (var pkgProp in tfmProp.Value.EnumerateObject())
                {
                    var parts = pkgProp.Name.Split('/');
                    if (parts.Length != 2)
                    {
                        continue;
                    }

                    var pkgFolder = Path.Combine(nugetRoot, parts[0].ToLowerInvariant(), parts[1]);
                    if (!pkgProp.Value.TryGetProperty("compile", out var compileObj))
                    {
                        continue;
                    }

                    foreach (var dllProp in compileObj.EnumerateObject())
                    {
                        if (!dllProp.Name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        var candidate = Path.Combine(pkgFolder, dllProp.Name.Replace('/', Path.DirectorySeparatorChar));
                        var fileName = Path.GetFileName(candidate);
                        if (File.Exists(candidate) && seenNames.Add(fileName))
                        {
                            refs.Add(MetadataReference.CreateFromFile(candidate));
                        }
                    }
                }
                break; // First TFM is sufficient
            }
        }
        catch (Exception)
        {
            return ImmutableArray<MetadataReference>.Empty;
        }

        return refs.ToImmutableArray();
    }

    public static ImmutableArray<CSharpProjectExtraction> ExtractProjects(
        string workspaceRoot,
        IEnumerable<string> csprojPaths,
        ISet<string> coreProjectRelPaths,
        ISet<string> shellProjectRelPaths)
    {
        var fullRoot = Path.GetFullPath(workspaceRoot);
        var orderedPaths = SortProjectsTopologically(csprojPaths.Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToList());
        var compiledRefs = new Dictionary<string, MetadataReference>(StringComparer.OrdinalIgnoreCase);
        var results = ImmutableArray.CreateBuilder<CSharpProjectExtraction>();

        foreach (var csproj in orderedPaths)
        {
            var extraction = ExtractSingleProject(
                fullRoot,
                csproj,
                coreProjectRelPaths,
                shellProjectRelPaths,
                compiledRefs);
            results.Add(extraction.Result);
            if (extraction.CompilationReference is not null)
            {
                compiledRefs[csproj] = extraction.CompilationReference;
            }
        }

        return results.ToImmutable();
    }

    private static List<string> SortProjectsTopologically(List<string> csprojPaths)
    {
        var pathSet = new HashSet<string>(csprojPaths, StringComparer.OrdinalIgnoreCase);
        var deps = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        foreach (var path in csprojPaths)
        {
            var dir = Path.GetDirectoryName(path) ?? ".";
            var list = new List<string>();
            try
            {
                var xdoc = XDocument.Load(path);
                foreach (var pr in xdoc.Descendants().Where(e => e.Name.LocalName == "ProjectReference"))
                {
                    var inc = pr.Attribute("Include")?.Value;
                    if (!string.IsNullOrWhiteSpace(inc))
                    {
                        var resolved = Path.GetFullPath(Path.Combine(dir, inc.Replace('\\', Path.DirectorySeparatorChar)));
                        if (pathSet.Contains(resolved))
                        {
                            list.Add(resolved);
                        }
                    }
                }
            }
            catch (Exception)
            {
                // Keep empty refs on malformed XML
            }
            deps[path] = list;
        }

        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var sorted = new List<string>();

        void Visit(string node)
        {
            if (!visited.Add(node))
            {
                return;
            }
            if (deps.TryGetValue(node, out var children))
            {
                foreach (var child in children)
                {
                    Visit(child);
                }
            }
            sorted.Add(node);
        }

        foreach (var p in csprojPaths.OrderBy(x => x, StringComparer.Ordinal))
        {
            Visit(p);
        }

        return sorted;
    }

    private sealed record SingleProjectCompileOutcome(
        CSharpProjectExtraction Result,
        MetadataReference? CompilationReference);

    private static SingleProjectCompileOutcome ExtractSingleProject(
        string workspaceRoot,
        string csprojPath,
        ISet<string> coreProjectRelPaths,
        ISet<string> shellProjectRelPaths,
        IReadOnlyDictionary<string, MetadataReference> siblingRefs)
    {
        var projName = Path.GetFileNameWithoutExtension(csprojPath);
        var projId = Loupe.Core.Grouping.sanitizeId("proj", projName);
        var projDir = Path.GetDirectoryName(csprojPath) ?? workspaceRoot;
        var relProjPath = Path.GetRelativePath(workspaceRoot, csprojPath).Replace('\\', '/');

        var tfms = new List<string>();
        var projRefs = new List<string>();
        var pkgRefs = new List<string>();
        var sdkAttr = "Microsoft.NET.Sdk";

        try
        {
            var xdoc = XDocument.Load(csprojPath);
            sdkAttr = xdoc.Root?.Attribute("Sdk")?.Value ?? "Microsoft.NET.Sdk";
            foreach (var el in xdoc.Descendants())
            {
                if (el.Name.LocalName is "TargetFramework" or "TargetFrameworks")
                {
                    foreach (var part in el.Value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        tfms.Add(part);
                    }
                }
                else if (el.Name.LocalName == "ProjectReference")
                {
                    var inc = el.Attribute("Include")?.Value;
                    if (!string.IsNullOrWhiteSpace(inc))
                    {
                        var fullRef = Path.GetFullPath(Path.Combine(projDir, inc.Replace('\\', Path.DirectorySeparatorChar)));
                        projRefs.Add(Path.GetRelativePath(workspaceRoot, fullRef).Replace('\\', '/'));
                    }
                }
                else if (el.Name.LocalName == "PackageReference")
                {
                    var inc = el.Attribute("Include")?.Value;
                    if (!string.IsNullOrWhiteSpace(inc))
                    {
                        pkgRefs.Add(inc);
                    }
                }
            }
        }
        catch (Exception)
        {
            // Keep defaults
        }

        var csFiles = Directory.Exists(projDir)
            ? Directory.GetFiles(projDir, "*.cs", SearchOption.AllDirectories)
                .Where(f => !f.Contains("/obj/", StringComparison.Ordinal)
                         && !f.Contains("\\obj\\", StringComparison.Ordinal)
                         && !f.Contains("/bin/", StringComparison.Ordinal)
                         && !f.Contains("\\bin\\", StringComparison.Ordinal))
                .OrderBy(f => f, StringComparer.Ordinal)
                .ToArray()
            : [];

        var parseOptions = new CSharpParseOptions(LanguageVersion.CSharp15);
        var syntaxTrees = new List<SyntaxTree>(csFiles.Length);
        var sourceFiles = ImmutableArray.CreateBuilder<Loupe.Core.SourceFileFact>();
        var fileDeps = ImmutableArray.CreateBuilder<Loupe.Core.FileDependencyFact>();
        var funcMetrics = ImmutableArray.CreateBuilder<Loupe.Core.FunctionMetricFact>();
        var totalLoc = 0;
        var isTestProj = projName.EndsWith(".Tests", StringComparison.OrdinalIgnoreCase) ||
                         projName.EndsWith(".Test", StringComparison.OrdinalIgnoreCase);

        foreach (var file in csFiles)
        {
            var text = File.ReadAllText(file);
            var fileLoc = text.Split('\n').Length;
            totalLoc += fileLoc;
            syntaxTrees.Add(CSharpSyntaxTree.ParseText(text, parseOptions, path: file));
            var relFile = Path.GetRelativePath(workspaceRoot, file).Replace('\\', '/');
            var fileRole = isTestProj
                ? "test"
                : file.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase)
                    ? "generated"
                    : "source";
            if (text.Length <= 512_000)
            {
                sourceFiles.Add(new Loupe.Core.SourceFileFact(relFile, projId, text, fileLoc, fileRole));
            }
        }

        var allRefs = new List<MetadataReference>();
        allRefs.AddRange(PlatformReferences.Value);
        allRefs.AddRange(ResolveNuGetAssetReferences(csprojPath));

        foreach (var prRel in projRefs)
        {
            var fullPr = Path.GetFullPath(Path.Combine(workspaceRoot, prRel));
            if (siblingRefs.TryGetValue(fullPr, out var metaRef))
            {
                allRefs.Add(metaRef);
            }
        }

        var compilation = CSharpCompilation.Create(
            projName,
            syntaxTrees,
            allRefs,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

        var role = ClassifyProjectRole(projName, relProjPath, sdkAttr, pkgRefs, coreProjectRelPaths, shellProjectRelPaths);
        var boundaryOrigin = coreProjectRelPaths.Contains(relProjPath)
            ? ".csassay.json (Core)"
            : shellProjectRelPaths.Contains(relProjPath)
                ? ".csassay.json (Shell)"
                : "heuristic";

        var endpoints = ImmutableArray.CreateBuilder<Loupe.Core.EndpointFact>();
        var domainTypes = ImmutableArray.CreateBuilder<Loupe.Core.DomainTypeFact>();
        var smartCtors = ImmutableArray.CreateBuilder<Tuple<string, string, Loupe.Core.SourceSpan>>();
        var resources = ImmutableArray.CreateBuilder<Loupe.Core.DataResourceFact>();
        var accesses = ImmutableArray.CreateBuilder<Loupe.Core.DataAccessFact>();
        var diBindings = ImmutableArray.CreateBuilder<Loupe.Core.DiBindingFact>();
        var symDeps = ImmutableArray.CreateBuilder<Loupe.Core.SymbolDependencyFact>();
        var extCalls = ImmutableArray.CreateBuilder<Tuple<string, string, string, Loupe.Core.SourceSpan>>();
        var stubs = ImmutableArray.CreateBuilder<Loupe.Core.StubOrWarningFact>();

        var discoveredTransitionsByUnion = new Dictionary<string, List<Loupe.Core.StateTransitionFact>>(StringComparer.Ordinal);
        var unionCaseNamesMap = new Dictionary<string, List<Loupe.Core.UnionCaseFact>>(StringComparer.Ordinal);
        var unionSpans = new Dictionary<string, (string ShortName, Loupe.Core.DomainUnionKind Kind, Loupe.Core.SourceSpan Span)>(StringComparer.Ordinal);

        // Pass 1: Collect C# 15 Native Unions, Closed Record Hierarchies, and Workers
        foreach (var tree in syntaxTrees)
        {
            var model = compilation.GetSemanticModel(tree);
            var root = tree.GetRoot();
            var relFile = Path.GetRelativePath(workspaceRoot, tree.FilePath).Replace('\\', '/');

            foreach (var typeDecl in root.DescendantNodes().OfType<BaseTypeDeclarationSyntax>())
            {
                if (model.GetDeclaredSymbol(typeDecl) is not INamedTypeSymbol namedType)
                {
                    continue;
                }

                var span = MakeSpan(relFile, typeDecl, namedType.Name);

                // Detect BackgroundService / IHostedService workers
                if (InheritsOrImplements(namedType, "BackgroundService") || InheritsOrImplements(namedType, "IHostedService"))
                {
                    endpoints.Add(new Loupe.Core.EndpointFact(
                        Loupe.Core.Grouping.sanitizeId("ep", projName + "_" + namedType.Name),
                        projId,
                        namedType.ToDisplayString(),
                        Loupe.Core.EndpointKind.NewBackgroundWorker(namedType.Name),
                        "Background hosted worker service",
                        FSharpList<string>.Empty,
                        span));
                }

                // Detect C# 15 native unions (`public readonly union ExpenseState(...)`)
                if (IsNativeUnion(namedType) || typeDecl.ToString().Contains(" union " + namedType.Name, StringComparison.Ordinal))
                {
                    var cases = ExtractNativeUnionCases(typeDecl, namedType, model);
                    if (cases.Count >= 2)
                    {
                        var fullName = namedType.ToDisplayString();
                        unionCaseNamesMap[fullName] = cases;
                        unionSpans[fullName] = (namedType.Name, Loupe.Core.DomainUnionKind.CSharpNativeUnion, span);
                    }
                }
                // Detect abstract record closed hierarchies
                else if (namedType.IsRecord && namedType.IsAbstract)
                {
                    var derivedCases = FindDerivedRecordsInCompilation(compilation, namedType);
                    if (derivedCases.Count >= 2)
                    {
                        var fullName = namedType.ToDisplayString();
                        unionCaseNamesMap[fullName] = derivedCases;
                        unionSpans[fullName] = (namedType.Name, Loupe.Core.DomainUnionKind.ClosedRecordHierarchy, span);
                    }
                }
            }
        }

        // Build reverse map: CaseShortName -> OwningUnionFullName
        var caseToUnion = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var kv in unionCaseNamesMap)
        {
            // Prefer larger state unions (>2 cases) if a case name ever overlaps
            foreach (var c in kv.Value)
            {
                if (!caseToUnion.ContainsKey(c.Name) || kv.Value.Count > 2)
                {
                    caseToUnion[c.Name] = kv.Key;
                }
            }
        }

        // Pass 2: Walk invocations, routes, DI registrations, SQL/DB/Kafka/Redis/OpenSearch calls, transitions, and dependencies
        foreach (var tree in syntaxTrees)
        {
            var model = compilation.GetSemanticModel(tree);
            var root = tree.GetRoot();
            var relFile = Path.GetRelativePath(workspaceRoot, tree.FilePath).Replace('\\', '/');

            // Track MapGroup prefixes in Minimal API files (`var api = app.MapGroup("/api")`)
            var routeGroups = ExtractRouteGroupVariables(root, model);

            // Walk method declarations for complexity, transitions, stubs, and symbol dependencies
            foreach (var methodDecl in root.DescendantNodes().OfType<MethodDeclarationSyntax>())
            {
                var methodSym = model.GetDeclaredSymbol(methodDecl);
                var ownerName = methodSym?.ContainingType?.ToDisplayString() ?? projName;
                var methodFull = ownerName + "." + methodDecl.Identifier.Text;
                var methodSpan = MakeSpan(relFile, methodDecl, methodDecl.Identifier.Text);
                funcMetrics.Add(MeasureCSharpMethod(relFile, methodDecl, methodFull));

                // Smart constructor detection (`Create` / `TryCreate` / `Parse` returning domain type or Result)
                if (methodSym is { IsStatic: true } &&
                    methodDecl.Identifier.Text is "Create" or "TryCreate" or "From" or "Validate" &&
                    role.IsFunctionalCore)
                {
                    smartCtors.Add(Tuple.Create(projId, methodFull, methodSpan));
                }

                // Extract state transitions inside domain transition methods
                ExtractSwitchTransitions(methodDecl, relFile, caseToUnion, discoveredTransitionsByUnion);

                // Stub detection (`throw new NotImplementedException`)
                foreach (var throwSyntax in methodDecl.DescendantNodes().OfType<ThrowExpressionSyntax>())
                {
                    if (throwSyntax.Expression.ToString().Contains("NotImplementedException", StringComparison.Ordinal))
                    {
                        stubs.Add(new Loupe.Core.StubOrWarningFact(projId, methodFull, "STUB", "Throws NotImplementedException", MakeSpan(relFile, throwSyntax, methodDecl.Identifier.Text)));
                    }
                }
                foreach (var throwStmt in methodDecl.DescendantNodes().OfType<ThrowStatementSyntax>())
                {
                    if (throwStmt.Expression?.ToString().Contains("NotImplementedException", StringComparison.Ordinal) == true)
                    {
                        stubs.Add(new Loupe.Core.StubOrWarningFact(projId, methodFull, "STUB", "Throws NotImplementedException", MakeSpan(relFile, throwStmt, methodDecl.Identifier.Text)));
                    }
                }
            }

            // Walk all invocations across top-level statements & methods
            var depCounts = new Dictionary<(string From, string To), (int Count, Loupe.Core.SourceSpan Span)>();

            foreach (var invocation in root.DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                var span = MakeSpan(relFile, invocation, GetInvocationMethodName(invocation));
                var enclosingOwner = GetEnclosingTypeOrProgramName(invocation, model, projName);
                var symInfo = model.GetSymbolInfo(invocation);
                var targetMethod = symInfo.Symbol as IMethodSymbol
                    ?? symInfo.CandidateSymbols.OfType<IMethodSymbol>().FirstOrDefault();

                if (targetMethod?.ContainingType is INamedTypeSymbol targetType)
                {
                    foreach (var loc in targetMethod.Locations)
                    {
                        if (loc.IsInSource && !string.IsNullOrEmpty(loc.SourceTree?.FilePath))
                        {
                            var targetRel = Path.GetRelativePath(workspaceRoot, loc.SourceTree.FilePath).Replace('\\', '/');
                            if (!string.Equals(targetRel, relFile, StringComparison.Ordinal))
                            {
                                fileDeps.Add(new Loupe.Core.FileDependencyFact(
                                    relFile,
                                    targetRel,
                                    targetType.Name + "." + targetMethod.Name,
                                    span.StartLine));
                            }
                            break;
                        }
                    }

                    var targetTypeName = targetType.ConstructedFrom.ToDisplayString();
                    if (!targetTypeName.StartsWith("System.", StringComparison.Ordinal) &&
                        !targetTypeName.StartsWith("Microsoft.", StringComparison.Ordinal) &&
                        !string.Equals(targetTypeName, enclosingOwner, StringComparison.Ordinal))
                    {
                        var key = (enclosingOwner, targetTypeName);
                        if (depCounts.TryGetValue(key, out var prev))
                        {
                            depCounts[key] = (prev.Count + 1, prev.Span);
                        }
                        else
                        {
                            depCounts[key] = (1, span);
                        }
                    }
                }

                // 1. ASP.NET Core Minimal API Routes (`MapGet`, `MapPost`, `MapPut`, `MapDelete`, `MapPatch`)
                InspectMinimalApiEndpoint(invocation, model, routeGroups, projId, projName, enclosingOwner, span, endpoints);

                // 2. IServiceCollection DI Registrations (`AddSingleton`, `AddScoped`, `AddTransient`, `AddHostedService`)
                InspectDiRegistration(invocation, model, projId, span, diBindings);

                // 3. Data & External Infrastructure Calls (`Npgsql`, `Dapper`, `EF Core`, `Kafka`, `Redis`, `OpenSearch`, `HttpClient`, `ReceiptBlobStore`)
                InspectInfrastructureCall(invocation, targetMethod, model, projId, enclosingOwner, span, resources, accesses, extCalls);
            }

            // Walk object creations (`new NpgsqlCommand(sql, ...)`, `new ReceiptBlobStore(...)`, `new HttpClient(...)`)
            foreach (var creation in root.DescendantNodes().OfType<BaseObjectCreationExpressionSyntax>())
            {
                var span = MakeSpan(relFile, creation, "new");
                var enclosingOwner = GetEnclosingTypeOrProgramName(creation, model, projName);
                var typeInfo = model.GetTypeInfo(creation).Type;
                var typeName = typeInfo?.ToDisplayString() ?? creation.ToString();

                if (typeName.Contains("NpgsqlCommand", StringComparison.Ordinal) ||
                    typeName.Contains("SqliteCommand", StringComparison.Ordinal) ||
                    typeName.Contains("SqlCommand", StringComparison.Ordinal))
                {
                    var storeKind = typeName.Contains("Sqlite", StringComparison.OrdinalIgnoreCase)
                        ? Loupe.Core.StoreKind.Sqlite
                        : Loupe.Core.StoreKind.Postgres;
                    var sqlArg = creation.ArgumentList?.Arguments.FirstOrDefault()?.Expression;
                    var sqlText = TryExtractStringText(sqlArg, model);
                    if (!string.IsNullOrWhiteSpace(sqlText))
                    {
                        RecordParsedSql(storeKind, projId, enclosingOwner, sqlText, span, resources, accesses);
                    }
                }
                else if (typeName.Contains("BlobStore", StringComparison.OrdinalIgnoreCase))
                {
                    var resId = Loupe.Core.Grouping.sanitizeId("blob", typeInfo?.Name ?? "BlobStore");
                    resources.Add(new Loupe.Core.DataResourceFact(
                        resId,
                        Loupe.Core.StoreKind.BlobOrFileStore,
                        typeInfo?.Name ?? "BlobStore",
                        "blobs",
                        Loupe.Core.DataResourceDetail.NewArtifactBucket(typeInfo?.Name ?? "BlobStore", "Content-addressed file/receipt blob store"),
                        Loupe.Core.EpistemicGrade.Exact,
                        span));
                    accesses.Add(new Loupe.Core.DataAccessFact(
                        projId,
                        enclosingOwner,
                        resId,
                        Loupe.Core.DataOperationKind.BlobReadWrite,
                        FSharpOption<string>.None,
                        Loupe.Core.EpistemicGrade.Exact,
                        FSharpOption<string>.None,
                        span));
                }
            }

            foreach (var kv in depCounts)
            {
                symDeps.Add(new Loupe.Core.SymbolDependencyFact(
                    projId,
                    kv.Key.From,
                    kv.Key.To,
                    kv.Value.Count,
                    kv.Value.Span));
            }
        }

        // Materialize DomainTypeFacts with their discovered transitions
        foreach (var kv in unionCaseNamesMap)
        {
            var fullName = kv.Key;
            var meta = unionSpans[fullName];
            var trList = discoveredTransitionsByUnion.TryGetValue(fullName, out var found)
                ? ListModule.OfSeq(found)
                : FSharpList<Loupe.Core.StateTransitionFact>.Empty;

            domainTypes.Add(new Loupe.Core.DomainTypeFact(
                Loupe.Core.Grouping.sanitizeId("du", meta.ShortName),
                projId,
                fullName,
                meta.ShortName,
                meta.Kind,
                ListModule.OfSeq(kv.Value),
                trList,
                FSharpList<string>.Empty,
                meta.Span));
        }

        var projectFact = new Loupe.Core.ProjectFact(
            projId,
            projName,
            relProjPath,
            Loupe.Core.SourceLanguage.CSharp,
            role,
            ListModule.OfSeq(tfms.Count > 0 ? tfms : ["net11.0"]),
            ListModule.OfSeq(projRefs),
            ListModule.OfSeq(pkgRefs),
            csFiles.Length,
            totalLoc,
            boundaryOrigin);

        MetadataReference? selfRef = null;
        try
        {
            selfRef = compilation.ToMetadataReference();
        }
        catch (Exception)
        {
            // Keep null if compilation reference emission fails
        }

        return new SingleProjectCompileOutcome(
            new CSharpProjectExtraction(
                projectFact,
                endpoints.ToImmutable(),
                domainTypes.ToImmutable(),
                smartCtors.ToImmutable(),
                resources.ToImmutable(),
                accesses.ToImmutable(),
                diBindings.ToImmutable(),
                symDeps.ToImmutable(),
                extCalls.ToImmutable(),
                stubs.ToImmutable(),
                sourceFiles.ToImmutable(),
                fileDeps.ToImmutable(),
                funcMetrics.ToImmutable()),
            selfRef);
    }

    private static Loupe.Core.FunctionMetricFact MeasureCSharpMethod(
        string relFile,
        MethodDeclarationSyntax methodDecl,
        string qualName)
    {
        var lineSpan = methodDecl.GetLocation().GetLineSpan();
        var startLine = lineSpan.StartLinePosition.Line + 1;
        var endLine = Math.Max(startLine, lineSpan.EndLinePosition.Line + 1);
        var complexity = 1;
        var maxNesting = 0;
        var deepestLine = startLine;

        void Walk(SyntaxNode node, int depth)
        {
            var increasesNesting = node is IfStatementSyntax or ForStatementSyntax or ForEachStatementSyntax
                or WhileStatementSyntax or DoStatementSyntax or SwitchStatementSyntax or SwitchExpressionSyntax
                or TryStatementSyntax or ConditionalExpressionSyntax;

            var isBranch = node is IfStatementSyntax or ForStatementSyntax or ForEachStatementSyntax
                or WhileStatementSyntax or DoStatementSyntax or SwitchSectionSyntax or SwitchExpressionArmSyntax
                or CatchClauseSyntax or ConditionalExpressionSyntax
                or BinaryExpressionSyntax { RawKind: (int)SyntaxKind.LogicalAndExpression or (int)SyntaxKind.LogicalOrExpression or (int)SyntaxKind.CoalesceExpression };

            if (isBranch)
            {
                complexity++;
            }

            var nextDepth = increasesNesting ? depth + 1 : depth;
            if (nextDepth > maxNesting)
            {
                maxNesting = nextDepth;
                deepestLine = node.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
            }

            foreach (var child in node.ChildNodes())
            {
                Walk(child, nextDepth);
            }
        }

        var body = (SyntaxNode?)methodDecl.Body ?? methodDecl.ExpressionBody;
        if (body is not null)
        {
            Walk(body, 0);
        }

        return new Loupe.Core.FunctionMetricFact(
            relFile,
            methodDecl.Identifier.Text,
            qualName,
            startLine,
            endLine,
            complexity,
            maxNesting,
            Math.Clamp(deepestLine, startLine, endLine));
    }

    private static Loupe.Core.ArchitecturalRole ClassifyProjectRole(
        string projName,
        string relPath,
        string sdkAttr,
        IReadOnlyList<string> pkgRefs,
        ISet<string> coreRelPaths,
        ISet<string> shellRelPaths)
    {
        var low = projName.ToLowerInvariant();
        if (low.EndsWith(".tests", StringComparison.Ordinal) ||
            low.EndsWith(".test", StringComparison.Ordinal) ||
            pkgRefs.Any(p => p.Contains("xunit", StringComparison.OrdinalIgnoreCase) || p.Contains("Test.Sdk", StringComparison.OrdinalIgnoreCase)))
        {
            return Loupe.Core.ArchitecturalRole.VerificationHarness;
        }
        if (coreRelPaths.Contains(relPath) || low.EndsWith(".domain", StringComparison.Ordinal) || low.EndsWith(".core", StringComparison.Ordinal))
        {
            return Loupe.Core.ArchitecturalRole.FunctionalCore;
        }
        if (sdkAttr.EndsWith(".Web", StringComparison.OrdinalIgnoreCase) || low.EndsWith(".api", StringComparison.Ordinal) || low.EndsWith(".cli", StringComparison.Ordinal))
        {
            return Loupe.Core.ArchitecturalRole.EntrySurface;
        }
        if (sdkAttr.EndsWith(".Worker", StringComparison.OrdinalIgnoreCase) || low.EndsWith(".worker", StringComparison.Ordinal))
        {
            return Loupe.Core.ArchitecturalRole.WorkerOrPipeline;
        }
        if (low.EndsWith(".infrastructure", StringComparison.Ordinal) || low.EndsWith(".adapter", StringComparison.Ordinal))
        {
            return Loupe.Core.ArchitecturalRole.PersistenceAdapter;
        }
        if (shellRelPaths.Contains(relPath) || low.EndsWith(".application", StringComparison.Ordinal))
        {
            return Loupe.Core.ArchitecturalRole.ApplicationOrchestrator;
        }
        return Loupe.Core.ArchitecturalRole.ApplicationOrchestrator;
    }

    private static List<Loupe.Core.UnionCaseFact> ExtractNativeUnionCases(
        BaseTypeDeclarationSyntax syntax,
        INamedTypeSymbol unionSymbol,
        SemanticModel model)
    {
        var cases = new List<Loupe.Core.UnionCaseFact>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        // 1. Check syntax parameter list (`public readonly union ExpenseState(Draft, Submitted, ...);`)
        if (syntax is TypeDeclarationSyntax tds && tds.ParameterList is not null)
        {
            foreach (var param in tds.ParameterList.Parameters)
            {
                var typeSyntax = param.Type;
                var caseTypeName = typeSyntax?.ToString() ?? param.Identifier.Text;
                if (string.IsNullOrWhiteSpace(caseTypeName))
                {
                    continue;
                }

                var fields = new List<Tuple<string, string>>();
                var resolvedSym = typeSyntax is not null
                    ? model.GetSymbolInfo(typeSyntax).Symbol as INamedTypeSymbol
                    : unionSymbol.ContainingNamespace.GetTypeMembers(caseTypeName).FirstOrDefault();

                if (resolvedSym is not null)
                {
                    var primaryCtor = resolvedSym.InstanceConstructors
                        .OrderByDescending(c => c.Parameters.Length)
                        .FirstOrDefault();
                    if (primaryCtor is not null)
                    {
                        foreach (var p in primaryCtor.Parameters)
                        {
                            fields.Add(Tuple.Create(p.Name, p.Type.Name));
                        }
                    }
                    caseTypeName = resolvedSym.Name;
                }

                if (seen.Add(caseTypeName))
                {
                    cases.Add(new Loupe.Core.UnionCaseFact(caseTypeName, ListModule.OfSeq(fields)));
                }
            }
        }

        // 2. Fallback: inspect implicit conversion operators / 1-arg constructors on unionSymbol
        if (cases.Count == 0)
        {
            foreach (var ctor in unionSymbol.InstanceConstructors.Where(c => c.Parameters.Length == 1))
            {
                var pType = ctor.Parameters[0].Type;
                if (!SymbolEqualityComparer.Default.Equals(pType, unionSymbol) && seen.Add(pType.Name))
                {
                    var fields = new List<Tuple<string, string>>();
                    if (pType is INamedTypeSymbol namedCase)
                    {
                        var cCtor = namedCase.InstanceConstructors.OrderByDescending(x => x.Parameters.Length).FirstOrDefault();
                        if (cCtor is not null)
                        {
                            foreach (var cp in cCtor.Parameters)
                            {
                                fields.Add(Tuple.Create(cp.Name, cp.Type.Name));
                            }
                        }
                    }
                    cases.Add(new Loupe.Core.UnionCaseFact(pType.Name, ListModule.OfSeq(fields)));
                }
            }
        }

        return cases;
    }

    private static List<Loupe.Core.UnionCaseFact> FindDerivedRecordsInCompilation(
        CSharpCompilation compilation,
        INamedTypeSymbol baseRecord)
    {
        var cases = new List<Loupe.Core.UnionCaseFact>();
        foreach (var tree in compilation.SyntaxTrees)
        {
            var model = compilation.GetSemanticModel(tree);
            foreach (var rec in tree.GetRoot().DescendantNodes().OfType<RecordDeclarationSyntax>())
            {
                if (model.GetDeclaredSymbol(rec) is INamedTypeSymbol sym &&
                    !sym.IsAbstract &&
                    SymbolEqualityComparer.Default.Equals(sym.BaseType, baseRecord))
                {
                    var fields = new List<Tuple<string, string>>();
                    var ctor = sym.InstanceConstructors.OrderByDescending(c => c.Parameters.Length).FirstOrDefault();
                    if (ctor is not null)
                    {
                        foreach (var p in ctor.Parameters)
                        {
                            fields.Add(Tuple.Create(p.Name, p.Type.Name));
                        }
                    }
                    cases.Add(new Loupe.Core.UnionCaseFact(sym.Name, ListModule.OfSeq(fields)));
                }
            }
        }
        return cases;
    }

    private static void ExtractSwitchTransitions(
        MethodDeclarationSyntax methodDecl,
        string relFile,
        IReadOnlyDictionary<string, string> caseToUnion,
        IDictionary<string, List<Loupe.Core.StateTransitionFact>> transitionsByUnion)
    {
        // Inspect binary `is` / switch arms and `with { State = new TargetCase(...) }` patterns
        var methodName = methodDecl.Identifier.Text;

        // Collect method-level guard preconditions (`c.State is Draft or NeedsMoreInfo`, `c.State is not PolicyChecked`)
        var methodPreStates = ExtractMentionedCaseNames(methodDecl.Body as SyntaxNode ?? methodDecl.ExpressionBody, caseToUnion, onlyPatterns: true);

        foreach (var switchExpr in methodDecl.DescendantNodes().OfType<SwitchExpressionSyntax>())
        {
            foreach (var arm in switchExpr.Arms)
            {
                var patternCases = ExtractMentionedCaseNames(arm.Pattern, caseToUnion, onlyPatterns: false);
                var guardCases = arm.WhenClause is not null
                    ? ExtractMentionedCaseNames(arm.WhenClause, caseToUnion, onlyPatterns: false)
                    : [];
                var exprPatternCases = ExtractIsPatternCases(arm.Expression, caseToUnion);
                var targetCreations = ExtractCreatedCaseNames(arm.Expression, caseToUnion);

                if (targetCreations.Count == 0)
                {
                    continue;
                }

                // Determine trigger label vs source states
                var firstTarget = targetCreations[0];
                var targetUnion = caseToUnion[firstTarget];

                var armTrigger = patternCases.FirstOrDefault(pc => caseToUnion.TryGetValue(pc, out var u) && u != targetUnion)
                    ?? methodName;

                var fromStates = patternCases
                    .Concat(guardCases)
                    .Concat(exprPatternCases)
                    .Concat(methodPreStates)
                    .Where(sc => caseToUnion.TryGetValue(sc, out var u) && u == targetUnion)
                    .Distinct(StringComparer.Ordinal)
                    .ToList();

                foreach (var targetCase in targetCreations.Where(tc => caseToUnion[tc] == targetUnion))
                {
                    foreach (var fromCase in fromStates)
                    {
                        if (fromCase != targetCase)
                        {
                            AddTransition(transitionsByUnion, targetUnion, new Loupe.Core.StateTransitionFact(
                                fromCase,
                                targetCase,
                                armTrigger,
                                targetCase.Contains("Reject", StringComparison.OrdinalIgnoreCase) || targetCase.Contains("Held", StringComparison.OrdinalIgnoreCase) || targetCase.Contains("Fail", StringComparison.OrdinalIgnoreCase),
                                Loupe.Core.EpistemicGrade.Exact,
                                MakeSpan(relFile, arm, armTrigger)));
                        }
                    }
                }
            }
        }

        // Also handle helper methods without a switch (`SubmitClaim`: `c.State is Draft or NeedsMoreInfo ? new Accepted(c with { State = new Submitted() })`)
        if (!methodDecl.DescendantNodes().OfType<SwitchExpressionSyntax>().Any())
        {
            var bodyNode = (SyntaxNode?)methodDecl.Body ?? methodDecl.ExpressionBody;
            if (bodyNode is not null)
            {
                var fromCases = ExtractIsPatternCases(bodyNode, caseToUnion);
                var toCases = ExtractCreatedCaseNames(bodyNode, caseToUnion);
                foreach (var toCase in toCases)
                {
                    var u = caseToUnion[toCase];
                    foreach (var fromCase in fromCases.Where(fc => caseToUnion[fc] == u && fc != toCase))
                    {
                        AddTransition(transitionsByUnion, u, new Loupe.Core.StateTransitionFact(
                            fromCase,
                            toCase,
                            methodName,
                            false,
                            Loupe.Core.EpistemicGrade.Exact,
                            MakeSpan(relFile, methodDecl, methodName)));
                    }
                }
            }
        }
    }

    private static void AddTransition(
        IDictionary<string, List<Loupe.Core.StateTransitionFact>> map,
        string unionName,
        Loupe.Core.StateTransitionFact fact)
    {
        if (!map.TryGetValue(unionName, out var list))
        {
            list = [];
            map[unionName] = list;
        }
        list.Add(fact);
    }

    private static List<string> ExtractMentionedCaseNames(
        SyntaxNode? node,
        IReadOnlyDictionary<string, string> caseToUnion,
        bool onlyPatterns)
    {
        var result = new List<string>();
        if (node is null)
        {
            return result;
        }

        var targets = onlyPatterns
            ? node.DescendantNodes().OfType<PatternSyntax>().SelectMany(p => p.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>())
            : node.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>();

        foreach (var id in targets)
        {
            if (caseToUnion.ContainsKey(id.Identifier.Text))
            {
                result.Add(id.Identifier.Text);
            }
        }
        return result;
    }

    private static List<string> ExtractIsPatternCases(
        SyntaxNode node,
        IReadOnlyDictionary<string, string> caseToUnion)
    {
        var result = new List<string>();
        foreach (var isPat in node.DescendantNodes().OfType<IsPatternExpressionSyntax>())
        {
            // Skip negated `is not (...)` guards when collecting positive source states unless single positive equality check (`is not PolicyChecked` early return guard!)
            var isEarlyReturnGuard = isPat.Pattern is UnaryPatternSyntax &&
                isPat.Parent is BinaryExpressionSyntax or IfStatementSyntax &&
                isPat.Ancestors().OfType<IfStatementSyntax>().Any(ifs => ifs.Statement.ToString().Contains("return", StringComparison.Ordinal));

            if (isPat.Pattern is UnaryPatternSyntax && !isEarlyReturnGuard)
            {
                continue;
            }

            foreach (var id in isPat.Pattern.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>())
            {
                if (caseToUnion.ContainsKey(id.Identifier.Text))
                {
                    result.Add(id.Identifier.Text);
                }
            }
        }
        return result;
    }

    private static List<string> ExtractCreatedCaseNames(
        SyntaxNode node,
        IReadOnlyDictionary<string, string> caseToUnion)
    {
        var result = new List<string>();
        foreach (var obj in node.DescendantNodesAndSelf().OfType<ObjectCreationExpressionSyntax>())
        {
            var typeName = obj.Type switch
            {
                IdentifierNameSyntax id => id.Identifier.Text,
                QualifiedNameSyntax q => q.Right.Identifier.Text,
                _ => obj.Type.ToString()
            };
            if (caseToUnion.ContainsKey(typeName))
            {
                result.Add(typeName);
            }
        }
        return result;
    }

    private static Dictionary<string, (string Prefix, string? AuthNote)> ExtractRouteGroupVariables(
        SyntaxNode root,
        SemanticModel model)
    {
        var map = new Dictionary<string, (string Prefix, string? AuthNote)>(StringComparer.Ordinal);
        foreach (var varDecl in root.DescendantNodes().OfType<VariableDeclaratorSyntax>())
        {
            if (varDecl.Initializer?.Value is not ExpressionSyntax initExpr)
            {
                continue;
            }

            var text = initExpr.ToString();
            if (!text.Contains("MapGroup(", StringComparison.Ordinal))
            {
                continue;
            }

            var mapGroupCall = initExpr.DescendantNodesAndSelf()
                .OfType<InvocationExpressionSyntax>()
                .FirstOrDefault(inv => GetInvocationMethodName(inv) == "MapGroup");
            if (mapGroupCall is null)
            {
                continue;
            }

            var prefix = TryExtractStringText(mapGroupCall.ArgumentList.Arguments.FirstOrDefault()?.Expression, model) ?? "";
            var auth = text.Contains("RequireAuthorization", StringComparison.Ordinal) ? "RequireAuthorization" : null;
            map[varDecl.Identifier.Text] = (prefix.TrimEnd('/'), auth);
        }
        return map;
    }

    private static void InspectMinimalApiEndpoint(
        InvocationExpressionSyntax invocation,
        SemanticModel model,
        IReadOnlyDictionary<string, (string Prefix, string? AuthNote)> routeGroups,
        string projId,
        string projName,
        string owner,
        Loupe.Core.SourceSpan span,
        ImmutableArray<Loupe.Core.EndpointFact>.Builder endpoints)
    {
        var methodName = GetInvocationMethodName(invocation);
        var httpVerb = methodName switch
        {
            "MapGet" => "GET",
            "MapPost" => "POST",
            "MapPut" => "PUT",
            "MapDelete" => "DELETE",
            "MapPatch" => "PATCH",
            "MapOpenApi" => "GET",
            _ => null
        };

        if (httpVerb is null)
        {
            return;
        }

        var route = methodName == "MapOpenApi"
            ? "/openapi/v1.json"
            : TryExtractStringText(invocation.ArgumentList.Arguments.FirstOrDefault()?.Expression, model) ?? "/";

        string? authNote = null;
        if (invocation.Expression is MemberAccessExpressionSyntax ma &&
            ma.Expression is IdentifierNameSyntax receiverId &&
            routeGroups.TryGetValue(receiverId.Identifier.Text, out var grp))
        {
            route = grp.Prefix + (route.StartsWith('/') ? route : "/" + route);
            authNote = grp.AuthNote;
        }

        var deps = new List<string>();
        if (invocation.ArgumentList.Arguments.Count >= 2 &&
            invocation.ArgumentList.Arguments[1].Expression is LambdaExpressionSyntax lambda)
        {
            var lambdaParams = lambda switch
            {
                ParenthesizedLambdaExpressionSyntax p => p.ParameterList.Parameters,
                _ => default
            };
            foreach (var lp in lambdaParams)
            {
                if (lp.Type is not null)
                {
                    var tName = lp.Type.ToString();
                    if (tName is not ("HttpContext" or "HttpRequest" or "CancellationToken" or "Guid" or "int" or "string" or "bool" or "int?"))
                    {
                        deps.Add(tName);
                    }
                }
            }
        }

        endpoints.Add(new Loupe.Core.EndpointFact(
            Loupe.Core.Grouping.sanitizeId("http", projName + "_" + httpVerb + "_" + route),
            projId,
            owner,
            Loupe.Core.EndpointKind.NewHttpRoute(
                httpVerb,
                route,
                authNote is not null ? FSharpOption<string>.Some(authNote) : FSharpOption<string>.None),
            httpVerb + " " + route + (authNote is not null ? " [" + authNote + "]" : ""),
            ListModule.OfSeq(deps),
            span));
    }

    private static void InspectDiRegistration(
        InvocationExpressionSyntax invocation,
        SemanticModel model,
        string projId,
        Loupe.Core.SourceSpan span,
        ImmutableArray<Loupe.Core.DiBindingFact>.Builder diBindings)
    {
        var methodName = GetInvocationMethodName(invocation);
        var lifetime = methodName switch
        {
            "AddSingleton" or "AddKeyedSingleton" => "Singleton",
            "AddScoped" or "AddKeyedScoped" => "Scoped",
            "AddTransient" or "AddKeyedTransient" => "Transient",
            "AddHostedService" => "HostedService",
            _ => null
        };

        if (lifetime is null)
        {
            return;
        }

        if (invocation.Expression is MemberAccessExpressionSyntax { Name: GenericNameSyntax genericName })
        {
            var typeArgs = genericName.TypeArgumentList.Arguments;
            if (typeArgs.Count == 2)
            {
                var svc = model.GetTypeInfo(typeArgs[0]).Type?.ToDisplayString() ?? typeArgs[0].ToString();
                var impl = model.GetTypeInfo(typeArgs[1]).Type?.ToDisplayString() ?? typeArgs[1].ToString();
                diBindings.Add(new Loupe.Core.DiBindingFact(projId, svc, impl, lifetime, span));
            }
            else if (typeArgs.Count == 1)
            {
                var svc = model.GetTypeInfo(typeArgs[0]).Type?.ToDisplayString() ?? typeArgs[0].ToString();
                var impl = svc;
                // Check factory lambda `s => new OpenAiReceiptExtractor(...)` or `s => s.GetRequiredService<PostgresExpenseStore>()`
                var argExpr = invocation.ArgumentList.Arguments.FirstOrDefault()?.Expression;
                if (argExpr is not null)
                {
                    var innerNew = argExpr.DescendantNodesAndSelf().OfType<ObjectCreationExpressionSyntax>().FirstOrDefault();
                    if (innerNew is not null)
                    {
                        impl = model.GetTypeInfo(innerNew).Type?.ToDisplayString() ?? innerNew.Type.ToString();
                    }
                    else
                    {
                        var getReq = argExpr.DescendantNodesAndSelf().OfType<GenericNameSyntax>()
                            .FirstOrDefault(g => g.Identifier.Text is "GetRequiredService" or "GetService");
                        if (getReq is { TypeArgumentList.Arguments.Count: 1 })
                        {
                            impl = model.GetTypeInfo(getReq.TypeArgumentList.Arguments[0]).Type?.ToDisplayString()
                                ?? getReq.TypeArgumentList.Arguments[0].ToString();
                        }
                    }
                }
                diBindings.Add(new Loupe.Core.DiBindingFact(projId, svc, impl, lifetime, span));
            }
        }
    }

    private static void InspectInfrastructureCall(
        InvocationExpressionSyntax invocation,
        IMethodSymbol? targetMethod,
        SemanticModel model,
        string projId,
        string owner,
        Loupe.Core.SourceSpan span,
        ImmutableArray<Loupe.Core.DataResourceFact>.Builder resources,
        ImmutableArray<Loupe.Core.DataAccessFact>.Builder accesses,
        ImmutableArray<Tuple<string, string, string, Loupe.Core.SourceSpan>>.Builder extCalls)
    {
        var methodName = GetInvocationMethodName(invocation);
        var receiverType = targetMethod?.ContainingType?.ToDisplayString() ?? "";

        // 1. Npgsql / ADO.NET / Dapper `CreateCommand(sql)`, `QueryAsync(sql)`, `ExecuteAsync(sql)`
        if (methodName is "CreateCommand" or "QueryAsync" or "QueryFirstOrDefaultAsync" or "QuerySingleAsync" or "ExecuteAsync" or "ExecuteScalarAsync")
        {
            foreach (var arg in invocation.ArgumentList.Arguments)
            {
                var sql = TryExtractStringText(arg.Expression, model);
                if (!string.IsNullOrWhiteSpace(sql) && LooksLikeSql(sql))
                {
                    var store = receiverType.Contains("Sqlite", StringComparison.OrdinalIgnoreCase)
                        ? Loupe.Core.StoreKind.Sqlite
                        : Loupe.Core.StoreKind.Postgres;
                    RecordParsedSql(store, projId, owner, sql, span, resources, accesses);
                }
            }
        }
        // 2. Confluent.Kafka `Produce` / `ProduceAsync` / `Subscribe`
        else if (receiverType.Contains("Confluent.Kafka", StringComparison.Ordinal) ||
                 methodName is "ProduceAsync" && invocation.ArgumentList.Arguments.Count >= 2)
        {
            var topic = TryExtractStringText(invocation.ArgumentList.Arguments.FirstOrDefault()?.Expression, model) ?? "kafka.topic";
            var resId = Loupe.Core.Grouping.sanitizeId("kafka", topic);
            resources.Add(new Loupe.Core.DataResourceFact(
                resId,
                Loupe.Core.StoreKind.Kafka,
                topic,
                "kafka",
                Loupe.Core.DataResourceDetail.NewKafkaTopic(topic, FSharpList<Loupe.Core.ColumnSchema>.Empty),
                Loupe.Core.EpistemicGrade.Exact,
                span));
            var op = methodName.StartsWith("Produce", StringComparison.Ordinal)
                ? Loupe.Core.DataOperationKind.PublishTopic
                : Loupe.Core.DataOperationKind.ConsumeTopic;
            accesses.Add(new Loupe.Core.DataAccessFact(
                projId, owner, resId, op, FSharpOption<string>.None, Loupe.Core.EpistemicGrade.Exact, FSharpOption<string>.None, span));
        }
        // 3. StackExchange.Redis / Valkey
        else if (receiverType.Contains("StackExchange.Redis", StringComparison.Ordinal))
        {
            var keyPrefix = TryExtractStringText(invocation.ArgumentList.Arguments.FirstOrDefault()?.Expression, model) ?? "valkey:keys";
            var resId = Loupe.Core.Grouping.sanitizeId("valkey", keyPrefix);
            resources.Add(new Loupe.Core.DataResourceFact(
                resId,
                Loupe.Core.StoreKind.Valkey,
                keyPrefix,
                "valkey",
                Loupe.Core.DataResourceDetail.NewValkeyKeyspace(keyPrefix, "String/Hash", FSharpOption<string>.None),
                Loupe.Core.EpistemicGrade.Exact,
                span));
            var op = methodName.Contains("Get", StringComparison.Ordinal)
                ? Loupe.Core.DataOperationKind.CacheRead
                : Loupe.Core.DataOperationKind.CacheWrite;
            accesses.Add(new Loupe.Core.DataAccessFact(
                projId, owner, resId, op, FSharpOption<string>.None, Loupe.Core.EpistemicGrade.Exact, FSharpOption<string>.None, span));
        }
        // 4. External HTTP Client calls (`HttpClient.PostAsync`, `SendAsync`, `GetAsync`)
        else if (receiverType.Contains("System.Net.Http.HttpClient", StringComparison.Ordinal) &&
                 methodName is "SendAsync" or "PostAsync" or "GetAsync" or "PutAsync" or "GetStringAsync")
        {
            var url = TryExtractStringText(invocation.ArgumentList.Arguments.FirstOrDefault()?.Expression, model) ?? "external-http";
            extCalls.Add(Tuple.Create(projId, owner, methodName + " " + url, span));
        }
    }

    private static void RecordParsedSql(
        Loupe.Core.StoreKind storeKind,
        string projId,
        string owner,
        string sqlText,
        Loupe.Core.SourceSpan span,
        ImmutableArray<Loupe.Core.DataResourceFact>.Builder resources,
        ImmutableArray<Loupe.Core.DataAccessFact>.Builder accesses)
    {
        var parsed = Loupe.Core.SqlParser.parseSqlText("public", sqlText);

        foreach (var created in parsed.CreatedTables)
        {
            var schema = created.Item1;
            var table = created.Item2;
            var cols = created.Item3;
            var isOutbox = created.Item4;
            var resId = Loupe.Core.Grouping.sanitizeId("tbl", schema + "_" + table);
            resources.Add(new Loupe.Core.DataResourceFact(
                resId,
                storeKind,
                table,
                schema,
                Loupe.Core.DataResourceDetail.NewRelationalTable(schema, table, cols, isOutbox),
                Loupe.Core.EpistemicGrade.Declared,
                span));
        }

        foreach (var opTuple in parsed.TableOps)
        {
            var schema = opTuple.Item1;
            var table = opTuple.Item2;
            var op = opTuple.Item3;
            var txNote = opTuple.Item4;
            var resId = Loupe.Core.Grouping.sanitizeId("tbl", schema + "_" + table);
            resources.Add(new Loupe.Core.DataResourceFact(
                resId,
                storeKind,
                table,
                schema,
                Loupe.Core.DataResourceDetail.NewRelationalTable(
                    schema,
                    table,
                    FSharpList<Loupe.Core.ColumnSchema>.Empty,
                    table.Contains("outbox", StringComparison.OrdinalIgnoreCase)),
                Loupe.Core.EpistemicGrade.Inferred,
                span));
            accesses.Add(new Loupe.Core.DataAccessFact(
                projId,
                owner,
                resId,
                op,
                FSharpOption<string>.None,
                Loupe.Core.EpistemicGrade.Inferred,
                txNote,
                span));
        }
    }

    private static bool LooksLikeSql(string text)
    {
        var upper = text.ToUpperInvariant();
        return upper.Contains("SELECT ") ||
               upper.Contains("INSERT INTO ") ||
               upper.Contains("UPDATE ") ||
               upper.Contains("DELETE FROM ") ||
               upper.Contains("CREATE TABLE ") ||
               upper.Contains("PG_ADVISORY_");
    }

    private static string? TryExtractStringText(ExpressionSyntax? expr, SemanticModel model)
    {
        if (expr is null)
        {
            return null;
        }

        var constVal = model.GetConstantValue(expr);
        if (constVal is { HasValue: true, Value: string s })
        {
            return s;
        }

        if (expr is LiteralExpressionSyntax lit && lit.IsKind(SyntaxKind.StringLiteralExpression))
        {
            return lit.Token.ValueText;
        }

        if (expr is InterpolatedStringExpressionSyntax interp)
        {
            return string.Concat(interp.Contents.Select(c =>
                c is InterpolatedStringTextSyntax txt ? txt.TextToken.ValueText : "{param}"));
        }

        return null;
    }

    private static bool InheritsOrImplements(INamedTypeSymbol symbol, string targetSimpleName)
    {
        var current = symbol.BaseType;
        while (current is not null)
        {
            if (string.Equals(current.Name, targetSimpleName, StringComparison.Ordinal))
            {
                return true;
            }
            current = current.BaseType;
        }
        return symbol.AllInterfaces.Any(i => string.Equals(i.Name, targetSimpleName, StringComparison.Ordinal));
    }

    private static string GetInvocationMethodName(InvocationExpressionSyntax invocation) =>
        invocation.Expression switch
        {
            MemberAccessExpressionSyntax ma => ma.Name.Identifier.Text,
            IdentifierNameSyntax id => id.Identifier.Text,
            GenericNameSyntax gn => gn.Identifier.Text,
            _ => "call"
        };

    private static string GetEnclosingTypeOrProgramName(SyntaxNode node, SemanticModel model, string fallback)
    {
        var typeDecl = node.Ancestors().OfType<BaseTypeDeclarationSyntax>().FirstOrDefault();
        if (typeDecl is not null && model.GetDeclaredSymbol(typeDecl) is INamedTypeSymbol sym)
        {
            return sym.ToDisplayString();
        }
        return fallback + ".Program";
    }

    private static Loupe.Core.SourceSpan MakeSpan(string relPath, SyntaxNode node, string label)
    {
        var lineSpan = node.GetLocation().GetLineSpan();
        return Loupe.Core.SourceSpanModule.normalize(
            relPath,
            lineSpan.StartLinePosition.Line + 1,
            lineSpan.EndLinePosition.Line + 1,
            label);
    }
}
