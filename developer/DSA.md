# Data Structures and Algorithms (DSA)

This file helps you select the correct data structure and algorithm.
Big-O gives the time cost as the data size (n) increases.

## Select a data structure

| Need | .NET type | Find | Add | Remove |
|------|-----------|------|-----|--------|
| Ordered list, index access | `List<T>` | O(n) | O(1)* | O(n) |
| Fast find by key | `Dictionary<TKey,TValue>` | O(1) | O(1) | O(1) |
| Unique values | `HashSet<T>` | O(1) | O(1) | O(1) |
| Sorted by key | `SortedDictionary<TKey,TValue>` | O(log n) | O(log n) | O(log n) |
| First in, first out | `Queue<T>` | - | O(1) | O(1) |
| Last in, first out | `Stack<T>` | - | O(1) | O(1) |
| Smallest item first | `PriorityQueue<T,TPriority>` | O(1) peek | O(log n) | O(log n) |
| Many threads | `ConcurrentDictionary`, `Channel<T>` | O(1) | O(1) | O(1) |
| Data that does not change | `FrozenDictionary`, `ImmutableArray<T>` | O(1) | - | - |

*Amortized.

## Rules

1. Use `Dictionary` or `HashSet` when you search by key in a loop.
2. Do not call `List.Contains()` inside a loop on large data. This gives O(n²).
3. Set the capacity when you know the size: `new List<T>(count)`.
4. Use `Span<T>` and `Memory<T>` to process slices without copies.
5. Use `StringBuilder` to join many strings in a loop.

## Common algorithms

| Problem | Algorithm | Cost |
|---------|-----------|------|
| Sort | `Array.Sort` / `List.Sort` (introsort) | O(n log n) |
| Search in sorted data | Binary search (`Array.BinarySearch`) | O(log n) |
| Shortest path, no weights | Breadth-first search | O(V + E) |
| Shortest path, weights | Dijkstra with `PriorityQueue` | O((V + E) log V) |
| Dependency order | Topological sort | O(V + E) |
| Repeated sub-problems | Dynamic programming with a cache | depends |
| Range sums | Prefix sum array | O(1) per query |
| Window over a sequence | Sliding window, two pointers | O(n) |

## Database rules

1. Add an index for each column in a frequent `WHERE` or `JOIN`.
2. Do not run a query inside a loop (N+1 problem).
3. Use paging for large lists.
4. Select only the columns that you need.

## Checklist

1. You know the Big-O cost of each loop on large data.
2. Lookups by key use a hash-based type.
3. Queries use indexes and paging.
