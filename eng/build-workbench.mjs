#!/usr/bin/env node
// Loupe -> Archify Code-Analysis Workbench & 2D/3D Module Atlas bridge.
// Feeds F# 11 (FCS) and C# 15 (Roslyn) compiler-extracted files, cross-file
// symbol dependencies, and cyclomatic complexity / nesting metrics into
// Archify's unmodified module-graph, rule-evaluation, and overlay/3D-Atlas engine.

import { createHash } from 'node:crypto';
import fs from 'node:fs';
import path from 'node:path';
import { pathToFileURL } from 'node:url';

const [, , archifyRootArg, inputJsonArg, irJsonArg, overviewHtmlArg, outHtmlArg] = process.argv;

if (!archifyRootArg || !inputJsonArg || !irJsonArg || !overviewHtmlArg || !outHtmlArg) {
  process.stderr.write(
    'usage: node build-workbench.mjs <archify-skill-root> <loupe-code-facts.json> <overview.architecture.json> <overview.html> <workbench.html>\n'
  );
  process.exit(64);
}

const codeAnalysisRoot = path.resolve(archifyRootArg, 'modules', 'code-analysis');
const { loadConfig } = await import(pathToFileURL(path.join(codeAnalysisRoot, 'lib', 'analysis.mjs')).href);
const { buildModuleGraph } = await import(pathToFileURL(path.join(codeAnalysisRoot, 'graphs', 'module.mjs')).href);
const { evaluate } = await import(pathToFileURL(path.join(codeAnalysisRoot, 'evaluate', 'index.mjs')).href);
const { reviewFindings } = await import(pathToFileURL(path.join(codeAnalysisRoot, 'lib', 'review.mjs')).href);
const { buildOverlay } = await import(pathToFileURL(path.join(codeAnalysisRoot, 'overlay', 'inject.mjs')).href);

const bundle = JSON.parse(fs.readFileSync(path.resolve(inputJsonArg), 'utf8'));
const irDoc = JSON.parse(fs.readFileSync(path.resolve(irJsonArg), 'utf8'));
const overviewHtml = fs.readFileSync(path.resolve(overviewHtmlArg), 'utf8');

const baseConfig = loadConfig(null);
const config = {
  ...baseConfig,
  modules: {
    ...(baseConfig.modules || {}),
    packageBoundaries: false,
    groups: bundle.groups || {},
  },
};

const rawFacts = {
  schema_version: 1,
  repository: {
    root: '.',
    revision: /^[a-f0-9]{40}$/i.test(bundle.revision || '') ? bundle.revision.toLowerCase() : null,
    sourceKind: 'working-tree',
    snapshotId: '',
    url: bundle.repoUrl || null,
    language: 'ts',
    adapter: 'Loupe (.NET 11 FCS 43.13 + Roslyn 5.12)',
    adapterRevision: 1,
  },
  files: bundle.files || [],
  imports: bundle.imports || [],
  functions: bundle.functions || [],
  symbols: [],
  calls: [],
  unresolved: {
    total: 0,
    dynamic: 0,
    specifiers: [],
  },
};

rawFacts.repository.snapshotId = createHash('sha256')
  .update(JSON.stringify(rawFacts))
  .digest('hex');

const graph = buildModuleGraph(rawFacts, config);
const findingsDoc = evaluate(graph, config, rawFacts);
const review = reviewFindings(findingsDoc.diagnostics, {
  baseline: null,
  previous: null,
  analysis: findingsDoc.analysis,
  files: rawFacts.files.map((f) => f.path),
});

// Remap componentMap module keys to actual built module IDs in graph.modules
const knownModuleIds = new Set(graph.modules.map((m) => m.id));
const resolvedMap = {};
for (const [compId, candidateIds] of Object.entries(bundle.componentMap || {})) {
  const valid = (candidateIds || []).filter((id) => knownModuleIds.has(id));
  if (valid.length > 0) {
    resolvedMap[compId] = valid;
  }
}

const run = {
  locale: 'en',
  openAnalysis: true,
  suppressed: config.ignore || [],
  exclude: config.exclude || [],
  otherLanguages: [],
  boundaries: config.boundaries || null,
  rules: findingsDoc.rules,
  duplicates: findingsDoc.analysis?.duplicates || null,
  external: [],
  review,
  verification: null,
};

const overlay = buildOverlay({
  ir: irDoc,
  graph,
  html: overviewHtml,
  map: Object.keys(resolvedMap).length > 0 ? resolvedMap : null,
  facts: rawFacts,
  findings: findingsDoc.diagnostics,
  findingsDocument: findingsDoc,
  sourceRoot: bundle.sourceRoot && fs.existsSync(bundle.sourceRoot) ? bundle.sourceRoot : null,
  run,
});

const outDir = path.dirname(path.resolve(outHtmlArg));
fs.mkdirSync(outDir, { recursive: true });
fs.writeFileSync(path.join(outDir, 'module-graph.json'), `${JSON.stringify(graph, null, 2)}\n`);
fs.writeFileSync(path.join(outDir, 'findings.json'), `${JSON.stringify(findingsDoc, null, 2)}\n`);
fs.writeFileSync(path.resolve(outHtmlArg), overlay.html);

process.stdout.write(
  JSON.stringify({
    ok: true,
    html: path.resolve(outHtmlArg),
    modules: graph.modules.length,
    edges: graph.edges.length,
    files: rawFacts.files.length,
    functions: rawFacts.functions.length,
    findings: findingsDoc.diagnostics.length,
    mappedComponents: overlay.mapped,
  }) + '\n'
);
