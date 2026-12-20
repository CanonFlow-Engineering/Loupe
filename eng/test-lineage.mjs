import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { runInNewContext } from 'node:vm';
import { test } from 'node:test';

const script = readFileSync(new URL('../ui/lineage.js', import.meta.url), 'utf8');
const lineage = runInNewContext(script + '\nloupeLineage');
test('every directed edge is visible once at each end, with original grade and order', () => {
  const ids = ['claims', 'claims_archive', 'index', 'unconnected'];
  const pairs = ids.slice(0, 3).flatMap((from) => ids.slice(0, 3).map((to) => Object.freeze({ from, to, grade: 'inferred' })));
  for (let mask = 0; mask < 2 ** pairs.length; mask += 1) {
    const edges = Object.freeze(pairs.filter((_, i) => (mask & (1 << i)) !== 0));
    const views = ids.map((id) => lineage(edges, id));
    for (const end of ['incoming', 'outgoing']) {
      const all = views.flatMap((view) => view[end]);
      assert.equal(all.length, edges.length);
      for (const edge of edges) {
        const id = end === 'incoming' ? edge.to : edge.from;
        assert.ok(views[ids.indexOf(id)][end].includes(edge));
      }
      for (const view of views) assert.deepEqual(view[end], edges.filter((edge) => view[end].includes(edge)));
    }
  }
});
test('parallel edges retain distinct grades, cycles are one step at a time', () => {
  const edges = [
    { from: 'a', to: 'b', grade: 'exact' },
    { from: 'a', to: 'b', grade: 'inferred' },
    { from: 'b', to: 'a', grade: 'declared' }
  ];
  assert.deepEqual(lineage(edges, 'a').outgoing, edges.slice(0, 2));
  assert.deepEqual(lineage(edges, 'a').incoming, edges.slice(2));
});
