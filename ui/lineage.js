// A classic script also works when the gallery is opened directly from disk.
// Preserve each receipt edge and its grade. Duplicate display names are common.
const loupeLineage = (edges, id) => ({
  incoming: edges.filter((edge) => edge.to === id),
  outgoing: edges.filter((edge) => edge.from === id)
});
