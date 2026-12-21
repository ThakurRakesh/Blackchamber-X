# Memory Management

.NET uses a garbage collector (GC) to release managed memory.
You must still release unmanaged resources and stop memory leaks.

## How the GC works

1. The GC puts new objects in generation 0.
2. Objects that stay alive move to generation 1 and then to generation 2.
3. Objects of 85,000 bytes or more go to the Large Object Heap (LOH).
4. A generation 2 collection takes more time. Keep long-life objects to a minimum.

## Release resources

1. Use `using` or `await using` for each `IDisposable` or `IAsyncDisposable` object.
2. Implement `IDisposable` if your class holds a stream, a connection, or a native handle.
3. Do not write a finalizer unless you hold a native handle directly. Use `SafeHandle`.

```csharp
await using var connection = new SqlConnection(connectionString);
await connection.OpenAsync(ct);
```

## Stop memory leaks

1. Unsubscribe from events when the subscriber closes.
2. Stop and dispose timers when the page or service stops.
3. Do not keep large objects in `static` fields.
4. Set a size limit and an expiry on each cache.
5. Use `IHttpClientFactory`. Do not create a new `HttpClient` for each call.
6. In MAUI and Blazor, release handlers in `OnDisappearing` or `Dispose`.

## Reduce allocations

1. Use `Span<T>`, `stackalloc`, and `ArrayPool<T>` in hot paths.
2. Use `StringBuilder` to join strings in loops.
3. Use `struct` only for small values (16 bytes or less).
4. Use `ValueTask` for async methods that often finish at once.
5. Stream large files. Do not load the full file into memory.

## Mobile rules (MAUI and Android)

1. Resize images before you show them.
2. Release bitmaps and media players when the screen closes.
3. Test on a low-memory device.

## Diagnose

1. Use `dotnet-counters` to watch GC and memory.
2. Use `dotnet-gcdump` or the Visual Studio memory profiler to find leaks.
3. Compare two snapshots. Look for objects that increase in count.

## Checklist

1. Each `IDisposable` object is disposed.
2. Each event subscription has an unsubscribe.
3. Each cache has a size limit.
4. Large files are streamed.
