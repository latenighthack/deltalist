# Delta List

> There are only two hard problems in mobile: cache invalidation and responsive lists

## One list, every platform

Write the list once in Kotlin, then render it natively on each platform. The
shared list below is bound to a view on all five supported targets.

### The list (shared Kotlin)

`DeltaList<T>` is a `Flow<Delta<T>>`: every mutation emits a `Delta` carrying the
full `items` snapshot plus a `Change` (a `Reload`, or the minimal set of
`Mutations`). Each binding applies that change efficiently — no manual diffing.

```kotlin
import com.latenighthack.deltalist.DeltaList
import com.latenighthack.deltalist.mutableDeltaListOf

data class Item(val id: String, val title: String)

class ListViewModel {
    private val _items = mutableDeltaListOf<Item>()
    val items: DeltaList<Item> = _items   // DeltaList<T> = Flow<Delta<T>>

    fun add(title: String) = _items.append(Item(randomId(), title))
    fun removeAt(index: Int) = _items.removeAt(index)
    fun clear() = _items.clear()
}
```

Every binding below consumes the same `viewModel.items`; only the view layer
differs.

#### Empty states are rows, not overlays

`ifEmpty` substitutes a single placeholder item while the list is empty, so the
empty state scrolls and lays out like any other cell and is bound to its own item
model — instead of being an overlay view toggled off item counts. Apply it last,
after any `lazyMap`, and before `sectionedDeltaList`/`concat`/`header` (per-section
placeholders come from applying it to each section's list):

```kotlin
val rows: DeltaList<Row> = _items
    .lazyMap<Item, Row> { Row.Content(it) }
    .ifEmpty { Row.Empty }
```

The placeholder factory runs at most once per collection and its instance is
reused, so binders that key per-row state on item identity see one stable row.
Emptiness is total size, so a paginated list with an unloaded tail is not empty.

### Android — Jetpack Compose

Collect the list as Compose state with `collectAsDeltaState()`
(`deltalist-android-compose`), then hand `delta.items` to a standard `LazyColumn`.

```kotlin
@Composable
fun ItemList(items: DeltaList<Item>) {
    val delta = items.collectAsDeltaState()
    LazyColumn {
        itemsIndexed(delta.items, key = { _, item -> item.id }) { _, item ->
            Text(item.title)
        }
    }
}
```

### Android — RecyclerView

Extend `DeltaAdapter<T, VH>` (`deltalist-android-recyclerview`); it applies deltas
as efficient adapter notifications. Read rows with `getItem(position)` and start
collection with `bind(owner)`. For `Stable` or `StableItem` rows, pass
`stableIds = true` to the adapter constructor (or call `setHasStableIds(true)`
before attachment). Asynchronous data cannot enable stable IDs after RecyclerView
registers its observer.

```kotlin
class ItemAdapter(items: DeltaList<Item>) : DeltaAdapter<Item, ItemAdapter.VH>(items) {
    class VH(val text: TextView) : RecyclerView.ViewHolder(text)

    override fun onCreateViewHolder(parent: ViewGroup, viewType: Int) =
        VH(TextView(parent.context))

    override fun onBindViewHolder(holder: VH, position: Int) {
        holder.text.text = getItem(position).title
    }
}

// Wire it up (Activity/Fragment):
recyclerView.layoutManager = LinearLayoutManager(this)
recyclerView.adapter = ItemAdapter(viewModel.items).also { it.bind(this) }
```

### iOS — SwiftUI

The `DeltaList<T>` wrapper (`DeltaListCore`) is an `ObservableObject`; collect the
Kotlin flow from a `.task`, which scopes the subscription to the view's lifetime.

```swift
struct ItemListView: View {
    let viewModel = ListViewModel()
    @StateObject private var list = DeltaList<Item>()

    var body: some View {
        List {
            ForEach(list.loadedItems, id: \.id) { item in
                Text(item.title)
            }
        }
        .task { await list.collect(viewModel.items) }
    }
}
```

### iOS — UIKit

`DeltaCollectionDataSource<T>` (`DeltaListCore`) drives a `UICollectionView`
directly; `bind(erased:)` collects the Kotlin flow and applies batch updates.

```swift
let dataSource = DeltaCollectionDataSource<Item>(
    collectionView: collectionView
) { collectionView, indexPath, item in
    collectionView.dequeueConfiguredReusableCell(
        using: cellRegistration, for: indexPath, item: item)
}
dataSource.bind(erased: viewModel.items)
```

### Apple — generated ViewModel list bindings

Frameworks such as BaseKit can adapt child ViewModels without replacing DeltaList's native engines.
Their generated `ViewModelListBinding<Raw, Element>` carries the original stream, exact child
classifier, identity, and row observation hook. It intentionally has no public map/filter/sort API:
semantic list transformations belong upstream in the ViewModel.

```swift
// SwiftUI (iOS and macOS)
DeltaListView(model.items) { ItemRow(model: $0) }

// Embeddable in a stack, grid, menu, or custom container
DeltaForEach(model.items) { ItemBadge(model: $0) }

// Soft/paginated list with unloaded slots
DeltaLazyListView(model.items, loading: { _ in ProgressView() }) { ItemRow(model: $0) }

// UIKit; the collection view retains the native DeltaCollectionDataSource
collectionView.items(model.items, cell: ItemCell.self)

// AppKit
collectionView.items(model.items, item: ItemCollectionViewItem.self)
```

Polymorphic bindings use a reusable `DeltaUICollectionViewCellMap` or
`DeltaNSCollectionViewItemMap`; the binding element is a generated, exhaustive, list-specific enum.

### Notification tray (Android and Apple)

A notifier makes the system tray another view of a list. An inserted item posts, an update
re-posts under the same identifier, a removal cancels, and a move does nothing. The Android notifier
is in `deltalist-android-notifications`; the Apple one, `DeltaNotifier`, ships in `DeltaListCore`.

For notifications that outlive the process, such as remote pushes, key each item by a durable ID.
The key is the notification's identity: the Android tag (with id `idBase`) and the iOS identifier,
used verbatim. The binding then works with notifications it didn't post:

- `adoptDelivered` adopts an item's notification that the tray already shows, such as one the OS
  displayed from a remote push or an earlier process posted, rather than posting it again. Only an
  item's first render adopts.
- `content` returning null (Swift: nil) keeps an item off the tray. Its notification is cancelled
  whether or not this notifier posted it, so list an item hidden rather than filtering it out.
- `itemState` without an initial value makes an item's first render wait for its first state.
- Survivors re-post only when `shouldRepost(old, new)` accepts them, on an update or a reload.
- `operations` reports each post, adoption and cancellation, so a caller that's about to lose its
  process (a push service, a notification action) can wait for the tray to apply its change.

Items are read through the list's lazy cache, so a `lazyMap`ped row keeps its object between
deltas.

```kotlin
// Android: bound for the application's lifetime, not a screen's
requests.notifier(context, key = { it.notificationId }) {
    channel("requests", "Requests", NotificationManagerCompat.IMPORTANCE_HIGH)
    adoptDelivered { request, delivered -> request.matches(delivered.notification.extras) }
    itemState(accessor = { it.isShown })
    content { request -> if (state != true) null else notification { setContentTitle(request.title) } }
}.bind(applicationScope)
```

```swift
// Apple
let notifier = DeltaNotifier<RequestItem>(tag: "requests", key: { $0.notificationId }) { scope in
    guard scope.state as? Bool == true else { return nil }
    return scope.content { $0.title = scope.item.title }
}
.adoptDelivered { request, delivered in request.matches(delivered.request.content.userInfo) }
.itemState { $0.isShown }
.bind(erased: viewModel.requests)
```

The stable-id forms (`withStableIds().notifier(context) { … }`, and
`DeltaNotifier(tag:idBase:stableId:…)`) name notifications `tag#(idBase + stableId)`. Those IDs
belong to the session, which suits notifications the app posts and clears while it runs.

### React

The `useDeltaList` hook (`deltalist-react`) returns one stable JavaScript `Proxy` that delegates
array reads to the current DeltaList snapshot. It supports indexed access, `map`, `forEach`, and
regular iteration without materializing a new array for every delta. Loaded lazy values are acquired
on access and released when the snapshot changes or the collection stops.

The hooks read the list through `useSyncExternalStore` (React 18 or later). Collection starts on
`Dispatchers.Unconfined` during the first render, so a source that emits on subscription, such as a
`MutableDeltaList` or a `StateFlow`, has its rows in that render. When the last component
unmounts, the collection stops after `ReactFlowStore.defaultGraceMillis` (1000 ms) unless another
mounts first, so StrictMode's remount reuses it. `ReactDeltaListStore` and
`ReactSectionedDeltaListStore` are the same stores without a hook, for code that keeps one list
per view model rather than per component; pass their `subscribe` and `getSnapshot` to
`useSyncExternalStore` and render their `proxy` or `handle`. `ReactFlowStore` does the same for
any `Flow`.

```jsx
import { useDeltaList } from 'your-kmp-module';

function ItemList({ viewModel }) {
    const items = useDeltaList(viewModel.items);
    return (
        <ul>
            {items.map((item) => (
                <li key={item.id}>{item.title}</li>
            ))}
        </ul>
    );
}
```

Soft positions are represented as sparse array holes, so ordinary iteration never fetches every
estimated row. Virtualized lists delegate their viewport explicitly:

```jsx
const items = useDeltaList(viewModel.items)

<VirtualList
    rowCount={items.totalSize}
    rowRenderer={({ index }) => items[index] === undefined
        ? <Skeleton />
        : <ItemRow item={items[index]} />}
    onRowsRendered={({ startIndex, stopIndex }) =>
        items.visibleRange(startIndex, stopIndex)}
/>
```

`visibleRange` acquires loaded lazy values, releases values outside the new range, and requests
unloaded positions. `revision` changes after every delta for virtualizers that cache rendered rows;
the proxy itself intentionally remains referentially stable.

A list rendered in place renders its unloaded positions as placeholders, as the iOS and Android
bindings do. Each placeholder's slot is requested while the placeholder is in view, and again after
each delta that leaves the slot unloaded:

```jsx
{items.mapSlots(
    (item) => <ItemRow key={item.key} item={item} />,
    (index, ref) => <Spinner key={`slot-${index}`} ref={ref} />,
)}
```

### Desktop — Qt, WinUI and a C ABI

Linux, Windows and macOS hosts reach the same Kotlin list through one C ABI. The
`deltalist-native` module exports it with `@CName` (`dl_` prefix) and declares it in
`deltalist-native/src/nativeInterop/cinterop/deltalist.h`; that header is the single definition.

**Targets.** `deltalist-core` and `deltalist-native` build for `linuxX64`, `linuxArm64`,
`mingwX64` and `macosArm64` (the development and test host). Windows ARM64 is not supported:
Kotlin/Native has no `mingwArm64` target.

**One Kotlin/Native library per app.** Each Kotlin/Native binary has its own runtime and
types, so deltalist, basekit and the app must be linked into the same shared library. The
app builds it; deltalist publishes klibs and the header only. This is the desktop form of
the Apple one-framework limitation above: a host cannot read a delta from a second
Kotlin/Native library.

**Runtime.** The host has one UI thread. It calls `dl_runtime_init(post, NULL)` first, on that
thread, with a `post` function that queues `run(arg)` on its UI loop (callable from any
thread). Kotlin code uses `DesktopDispatchers.Main`, a dispatcher built on `post` that behaves
like `Dispatchers.Main.immediate`. Every `dl_` function is called on the UI thread, and every
callback is made on it. Debug builds of the Kotlin binary abort with the function name on a
call from another thread, or before `dl_runtime_init`; release builds do not check.

**Handles, values and errors.**
- A function that returns a handle (`dl_list_collect`, `dl_view_acquire`, `dl_sectioned_collect`,
  ...) gives ownership to the caller, who releases it exactly once with the matching
  `dl_*_release`. A second release is a no-op, logged in debug builds.
- `dl_view_release` and `dl_sview_release` stop callbacks before they return and release
  every lease the view still tracks.
- `void* ctx` is never dereferenced or freed by Kotlin. Keep it valid until the view is released.
- `dl_handle` is an opaque reference to a Kotlin object (a list item). Release it with
  `dl_handle_release`.
- `dl_value` is a tagged union (`DL_NULL`, `DL_BOOL`, `DL_INT`, `DL_DOUBLE`, `DL_STRING`,
  `DL_BYTES`, `DL_HANDLE`). Kotlin cannot return a struct by value, so functions that produce one
  (`dl_view_key`, `dl_sview_section_key`, `dl_sview_item_key`) write it through a `dl_value* out`
  parameter. The caller owns it and frees it with `dl_value_free`. Values passed in are borrowed
  for the call.
- No Kotlin exception crosses the boundary. A failed source reaches the `failed` callback with a
  `dl_error`, which the callee releases with `dl_error_release`. Read it with `dl_error_message`
  and `dl_error_kind` (a `dl_error_code`).

**Kotlin producer API.** Code that hands a list to a host wraps it with `forDesktop` and gives
the host a `dl_list*` with `toHandle()` (package `com.latenighthack.deltalist.nativeabi`). The
host releases it with `dl_list_release`.

```kotlin
import com.latenighthack.deltalist.nativeabi.c.dl_list_s
import com.latenighthack.deltalist.nativeabi.forDesktop
import com.latenighthack.deltalist.nativeabi.toHandle
import kotlinx.cinterop.CPointer

// kind: the row kind the host switches on. key: an optional nominal key; without it the key is the
// item's stable id (for example from withStableIds()).
@CName("app_items")   // an app export; the host receives an owned dl_list*
fun appItems(): CPointer<dl_list_s> =
    currentModel.items.forDesktop(kind = { 0 }, key = { it.id }).toHandle()
```

The `dl_list_s` type comes from the `deltalist-native` cinterop klib, which is published beside
each target's klib. A sectioned list uses `SectionedDeltaList.forDesktop(kind, headerKind)` and
gives a `dl_slist*` the same way.

Items cross as `dl_handle`; the app reads them in its own exported functions with
`itemOrNull<T>()`. It returns null for NULL, a released handle, a handle that is not an item
handle (such as a `dl_list*`), or an item that is not a `T`. Like the `dl_` functions it is called
on the UI thread, and it does not take over the handle. How a value goes back to the host is the
app's choice; this one copies a title into the host's buffer and returns its length:

```kotlin
import cnames.structs.dl_handle_s
import com.latenighthack.deltalist.nativeabi.itemOrNull
import kotlinx.cinterop.ByteVar
import kotlinx.cinterop.CPointer
import kotlinx.cinterop.set

@CName("app_item_title")   // int64_t app_item_title(dl_handle* item, char* buffer, int64_t capacity)
fun appItemTitle(item: CPointer<dl_handle_s>?, buffer: CPointer<ByteVar>?, capacity: Long): Long {
    val title = item.itemOrNull<Item>()?.title?.encodeToByteArray() ?: return -1
    if (buffer != null && capacity > title.size) {
        title.forEachIndexed { i, byte -> buffer[i] = byte }
        buffer[title.size] = 0
    }
    return title.size.toLong()
}
```

**Collecting a list.** Each `Delta` is delivered to `dl_list_callbacks` flat: `begin`, then
either `reload(count)` or the mutations (`insert`, `remove`, `move`, `update`), then `end`.
The first delivery is always a reload, and callbacks run on a later turn of the UI loop, never
inside `dl_list_collect`. Mutations are in running coordinates: each index is relative to the
list after the previous callback, as `applyChange` applies them. `move(from, to)` removes at
`from`, then inserts at `to` in the list without the item. Moves are single, so a move of
several items arrives as several `move` calls. A change that does not fit the previous
emission arrives as a `reload`. Between `begin` and `end`, a host may read `dl_view_count`,
`dl_view_kind` and `dl_view_key` for running positions, for example an inserted row right after
its `insert`; outside a delta, indexes are in the current snapshot.

```c
#include <stdio.h>
#include "deltalist.h"

typedef struct { dl_view* view; int64_t rows; } Host;

static void on_begin(void* ctx)  { (void)ctx; /* beginUpdates() */ }
static void on_reload(void* ctx, int64_t count) { ((Host*)ctx)->rows = count; /* reset the model */ }
static void on_insert(void* ctx, int64_t index, int64_t count) {
    Host* h = ctx;
    for (int64_t i = index; i < index + count; i++) {
        dl_value key = {0};
        dl_view_key(h->view, i, &key);          /* readable right after the insert */
        int32_t kind = dl_view_kind(h->view, i);
        /* ... create the row for (kind, key) ... */
        dl_value_free(&key);
    }
    h->rows += count;
}
static void on_remove(void* ctx, int64_t index, int64_t count) { (void)index; ((Host*)ctx)->rows -= count; }
static void on_move(void* ctx, int64_t from, int64_t to) { (void)ctx; (void)from; (void)to; }
static void on_update(void* ctx, int64_t index, int64_t count) { (void)ctx; (void)index; (void)count; }
static void on_end(void* ctx)    { (void)ctx; /* endUpdates() */ }
static void on_failed(void* ctx, dl_error* e) { (void)ctx; fputs(dl_error_message(e), stderr); dl_error_release(e); }

void host_start(dl_list* list, Host* host) {
    static const dl_list_callbacks cb = {
        on_begin, on_reload, on_insert, on_remove, on_move, on_update, on_end, on_failed,
    };
    host->view = dl_list_collect(list, &cb, host);   /* returns an owned dl_view* */
}
void host_stop(dl_list* list, Host* host) {
    dl_view_release(host->view);   /* callbacks stop before this returns */
    dl_list_release(list);
}
```

**Leases.** `dl_view_acquire(view, index)` pins the item at a position and returns an owned
`dl_lease*`, or NULL when the slot is not loaded. `dl_lease_item` gives the item as a borrowed
`dl_handle*`, valid while the lease is held. Release with `dl_lease_release`. A lease follows
its item through moves; releasing after the item was removed, or after a reload, is safe and
never evicts a replacement at the same index. To hand a mounted row to a newer snapshot,
acquire the successor before releasing the previous lease. The host's adapter owns every lease,
as on Android, Apple and React; basekit does not acquire or release them.

**Soft slots and visible range.** A paginated list can have unloaded positions. `dl_view_slot`
reports `DL_SLOT_LOADED` or `DL_SLOT_NOT_LOADED` without pinning or requesting, and an unloaded
slot has no kind (`-1`), key or item. Show a placeholder, call `dl_view_request` while it is
shown, and again after each delta that leaves the slot unloaded, as React's `mapSlots` does.
`dl_view_visible_range(view, first, last)` requests the unloaded positions in a range, as
React's `visibleRange` does; it never acquires.

**Sectioned lists.** `dl_sectioned_collect` takes `dl_sectioned_callbacks` and returns a
`dl_sview*`; release it with `dl_sview_release` and the source with `dl_slist_release`. As in
the UIKit and AppKit data sources, each section shows its contiguous loaded prefix:
`dl_sview_item_count(view, section)` is the length of that prefix, and item indexes are
positions in it. Keys come from `SectionedStableIds` (`dl_sview_section_key`,
`dl_sview_item_key`). Callbacks are `sections_inserted`, `sections_removed`, `section_moved`,
`section_updated` and `items(section, op, a, b)`, where `op` is a `dl_items_op`:
`DL_ITEMS_INSERT` and `DL_ITEMS_REMOVE` (`a` = index, `b` = count), `DL_ITEMS_MOVE` (`a` = from,
`b` = to, single item) and `DL_ITEMS_UPDATE` (`a` = index, `b` = count). A reload arrives as
`reload`. A change the host cannot express in terms of its visible rows, such as a page that
extends the loaded prefix, arrives as `section_updated(section)`: re-read that section's header
and all of its rows. `section_updated` is also how a header update arrives. There is no
sectioned visible-range function. To page a section in, request the next position when the end of
the section is on screen:

```c
dl_sview_request_item(view, section, dl_sview_item_count(view, section));
```

Headers and rows are leased with `dl_sview_acquire_header` and `dl_sview_acquire_item`, and
read with `dl_lease_item` and `dl_lease_release` as above.

**Where the header lives.** The header is
`deltalist-native/src/nativeInterop/cinterop/deltalist.h`, and it is published as the `headers`
zip of `deltalist-native` (`include/deltalist.h`); see PUBLISHING.md for how to fetch it.

**Testing.** `deltalist-native` runs its `nativeTest` suites on `macosArm64` and `linuxX64`, and on
`mingwX64` under Wine, calling the exported functions as a host would. `:deltalist-native:checkDeltalistExports`
checks that every function declared in `deltalist.h` is an exported symbol of the real shared
library. Without a Linux or Windows machine, `scripts/linux-test.sh <test.kexe>` runs a
`linuxX64` test executable in a Linux container (Docker), and `scripts/wine-test.sh <test.exe>`
runs a `mingwX64` test executable under Wine (Docker, or `WINE_TEST_NATIVE=1` with Wine installed).
Build the executables with `./gradlew :deltalist-native:linkDebugTestLinuxX64` and
`:deltalist-native:linkDebugTestMingwX64`.

**WinUI.** The adapter lives in `deltalist-winui/` and ships as two NuGet packages, versioned with
`VERSION_NAME` (see PUBLISHING.md). `Latenighthack.DeltaList.Core` (net8.0, no UI dependency) holds the
`LibraryImport` bindings to the C ABI, `DeltaCollection`, `DeltaSlot`, `ViewModelCollection<TRow>`,
`SectionedDeltaCollection` and `DeltaSection`. `Latenighthack.DeltaList.WinUI` (net8.0-windows10.0.19041.0, WinUI 3)
adds the `DeltaList.Enabled` attached property, `DeltaSlotTemplateSelector` and `DeltaGrouping`. Declare the
namespace and bind a list:

```xml
xmlns:dl="using:Latenighthack.DeltaList.WinUI"

<ListView ItemsSource="{x:Bind ViewModel.Results}"
          dl:DeltaList.Enabled="True"
          ItemTemplateSelector="{StaticResource SearchResultsTemplateSelector}" />
```

Initialize once on the UI thread, before any list is collected:

```csharp
DeltaListWinUI.Initialize(DispatcherQueue.GetForCurrentThread());
```

The native library is your app's own Kotlin/Native shared library (see above). Name it with the
`DeltaListNativeLibrary` MSBuild property, which Core's `build/` targets turn into a runtime option, or pass it as
`Initialize(queue, nativeLibrary)`.

```xml
<PropertyGroup>
  <DeltaListNativeLibrary>myapp_native.dll</DeltaListNativeLibrary>
</PropertyGroup>
```

A `DeltaCollection` is an `IList` of `DeltaSlot`, one per position. A slot has `Kind` (the row kind, `-1` while not
loaded), `Key` (the stable key), `IsLoaded` and `Value`. Templates bind to `Value`; placeholders bind to `IsLoaded`.
`DeltaSlotTemplateSelector` picks a template from `Kind` without leasing the row: set `PlaceholderTemplate` for unloaded
slots, `DefaultTemplate` as a fallback, and a `KindTemplate` entry per kind (or subclass it and override
`SelectTemplateForKind`):

```xml
<dl:DeltaSlotTemplateSelector x:Key="SearchResultsTemplateSelector" PlaceholderTemplate="{StaticResource Placeholder}">
  <dl:KindTemplate Kind="0" Template="{StaticResource Message}" />
</dl:DeltaSlotTemplateSelector>
```

**Leases.** The binding owns every lease. When a container is realized it leases the row and `Value` is created from
the item; when it is recycled or the control unloads, the lease is released. Apps and basekit never acquire or release,
and the collection's indexer never pins: it returns the cached slot for a position. The realized range is also
reported as a visible range, which requests unloaded positions. `ViewModelCollection<TRow>` is the base for generated
lists: it creates a `TRow` when a slot is realized and disposes it (when `IDisposable`) on unrealize, removal or
`Dispose`. It has no map, filter or sort.

**Sectioned lists.** `SectionedDeltaCollection` holds `DeltaSection` objects, each with a `Header` slot and the rows.
Group a ListView or GridView with `DeltaGrouping.CreateViewSource` (a `CollectionViewSource` with
`IsSourceGrouped="True"` over the `SectionedDeltaCollection`) and give the `GroupStyle` a header template bound to `Header.Value`. The collection pins headers itself, so
the binding never leases them, and headers are sticky by default (the `ItemsStackPanel` default).

```xml
<ListView ItemsSource="{x:Bind GroupedResults}" dl:DeltaList.Enabled="True"
          ItemTemplateSelector="{StaticResource RowSelector}">
  <ListView.GroupStyle>
    <GroupStyle HidesIfEmpty="False">
      <GroupStyle.HeaderTemplate>
        <DataTemplate><TextBlock Text="{Binding Header.Value.Title}" /></DataTemplate>
      </GroupStyle.HeaderTemplate>
    </GroupStyle>
  </ListView.GroupStyle>
</ListView>
```

An empty section keeps its header, as on the other platforms, so leave `HidesIfEmpty` at `False` and do not hide it.

`ItemsRepeater` is supported by the same `DeltaList.Enabled` property. Rows expose `PositionInSet` and `SizeOfSet` to
UI Automation, so screen readers announce "item 3 of 40" and not the number of realized containers.

**Events.** Each native `insert`, `remove`, `update` and `move` becomes one `INotifyCollectionChanged` event for a
single item, in running coordinates, so the control keeps scroll position and container identity. `Reload` raises
`Reset`. `MoveMode` (`Move` or `RemoveAdd`, per collection, with `DeltaCollection.DefaultMoveMode` for new ones)
chooses between a `Move` event and a `Remove` followed by an `Add` of the same slot. `Move` is the default; whether the
WinUI controls accept it is verified by the Windows CI job, and the default may change to `RemoveAdd`.
Failures arrive on `Failed` and `Error`.

**Platform adapters.** The WinUI (C#) adapter is in `deltalist-winui/` (see **WinUI** above) and the Qt (C++)
adapter is in `deltalist-qt/` (see **Qt** below). Other hosts can use the C ABI above directly.

**Qt.** The adapter lives in `deltalist-qt/`. It is C++20 source and QML over `deltalist.h`, not a binary: the app compiles it with
its own compiler and Qt. It is published as `deltalist-qt-<version>-sources.zip`
(`com.latenighthack.deltalist:deltalist-qt:<version>:sources@zip`; fetch it as PUBLISHING.md
describes for zips) and holds the CMake target `deltalist::qt`. It needs Qt 6.8 (Core, Qml, Quick;
Test for its tests), CMake 3.21+ and GCC 12+, Clang 15+ or Apple Clang. C++ types are in the
namespace `deltalist`; QML imports `DeltaList`.

```cmake
set(DELTALIST_INCLUDE_DIR "${CMAKE_SOURCE_DIR}/third_party/deltalist-native/include") # has deltalist.h
add_subdirectory(third_party/deltalist-qt)
target_link_libraries(myapp PRIVATE deltalist::qt <your Kotlin/Native library>)
```

The app links its own Kotlin/Native library, which supplies the `dl_` symbols. Initialize once on the GUI
thread, after the application object exists and before any model is created. This is the counterpart of
WinUI's `DeltaListRuntime.Initialize`; in a basekit app, basekit's runtime calls it.

```cpp
#include <deltalist/qt/Runtime.h>

deltalist::Runtime::initialize();

deltalist::ViewModelListModel results(app_items(),
    [](int kind, dl_handle* item) -> QObject* { return new ResultRow(kind, item); });
```

**`DeltaListModel`** is a `QAbstractListModel` that owns a `dl_list*`; destroying it releases the
view and the list. Its roles are `kind` (-1 when not loaded), `key`, `loaded` and `row` (the row
object of a mounted `DeltaListRow`, or null). Reading a role never pins or requests. It has
`count`, `requestVisible(first, last)`, `request(index)` and a `failed(message, code)` signal.

| Callback | Qt notification |
|---|---|
| `reload` | `beginResetModel` / `endResetModel` |
| `insert` | `beginInsertRows` / `endInsertRows` |
| `remove` | `beginRemoveRows` / `endRemoveRows` |
| `move` | `beginMoveRows` / `endMoveRows` |
| `update` | `dataChanged` |
| `end` | `countChanged` (when the count changed) and `deltaApplied` |

Destroying a model releases its leases but leaves a `ListView`'s delegates in place with empty
rows, so set the view's `model` to null before deleting the model.

**`ViewModelListModel`** is a `DeltaListModel` with a row factory, which builds the object a leased
row shows. The object has `CppOwnership` and is `deleteLater()`'d when its lease is released. There
is no map, filter or sort: transform the list in Kotlin.

**`DeltaListRow`** holds the lease of one mounted row. Put one in each item delegate. It acquires
when the component completes, releases when it is destroyed and keeps its lease through moves.
When a different item takes the row, it acquires the successor before releasing. With
`reuseItems`, a delegate in the view's reuse pool holds no lease or row object; `DeltaListRow`
sees the pooling itself and acquires again on reuse. An unloaded slot
is requested, again after each delta that leaves it unloaded. It exposes `value`, `key`, `kind`,
`loaded`, `index` and `count` (for accessible names), and gives the delegate
`Accessible.role: Accessible.ListItem` if it sets none.

```qml
import QtQuick
import QtQuick.Controls
import Qt.labs.qmlmodels
import DeltaList

ListView {
    model: results          // a DeltaListModel
    delegate: DelegateChooser {
        role: "kind"
        DelegateChoice { roleValue: 0; ItemRowDelegate {} }
        DelegateChoice { roleValue: 1; EmptyRowDelegate {} }
        DelegateChoice { roleValue: -1; PlaceholderDelegate {} }
    }
}

// ItemRowDelegate.qml
Item {
    id: row
    required property int index
    width: ListView.view ? ListView.view.width : 0
    height: 40              // a delegate with no height makes the view create every row
    DeltaListRow {
        id: lease
        // ListView.view is attached to the delegate's root item only.
        model: row.ListView.view ? row.ListView.view.model : null
        index: parent.index
    }
    Label { text: lease.value ? lease.value.title : "" }
}
```

**`SectionedDeltaListModel`** owns a `dl_slist*` and flattens the sections into rows; headers are
not rows. `ListView` draws a header only above rows, so a section with no items has one empty section
row and shows its header, as on the other platforms: its `kind` is
`SectionedDeltaListModel.EmptySectionKind` (-2), it has no key and takes no item lease (a paged
section with nothing loaded shows it too; call `requestMore` from it). It adds the roles `section` (the section key as a string) and `sectionIndex`. It holds a
lease on each section's header and builds header objects with an optional factory, read with
`headerAt(sectionIndex)` or `headerForSection(section)`. Each section shows its contiguous loaded
prefix; call `requestMore(sectionIndex)` when its last row appears.

```qml
// import Qt.labs.qmlmodels, import DeltaList
ListView {
    id: list
    model: sections         // a SectionedDeltaListModel
    delegate: DelegateChooser {
        role: "kind"
        DelegateChoice { roleValue: 0; ItemRowDelegate {} }
        DelegateChoice {
            roleValue: SectionedDeltaListModel.EmptySectionKind
            Label { text: "No items" }
        }
    }
    section.property: "section"
    section.criteria: ViewSection.FullString
    section.labelPositioning: ViewSection.InlineLabels | ViewSection.CurrentLabelAtStart
    section.delegate: Label {
        required property string section
        // Reading sectionCount re-runs the call when headers change.
        // Null-safe: the view's model is set to null before the model is deleted.
        readonly property var header: list.model && list.model.sectionCount >= 0
            ? list.model.headerForSection(section) : null
        text: header ? header.title : ""
    }
}
```

**Testing.** `deltalist-qt/tests/run-tests.sh` runs the Qt Test and Qt Quick Test suites against
the `:demo-native` library on a macOS arm64 or Linux x64 host. `deltalist-qt/ci/linux-test.sh` runs
them with Qt 6.8 in Docker (`linux/amd64`); build the library first with
`./gradlew :demo-native:linkDeltalist_demoDebugSharedLinuxX64`. Both scripts first run unit tests
against a fake of the C ABI, which need no Kotlin library:
`cmake -S deltalist-qt -B build -DDELTALIST_QT_BUILD_TESTS=ON && cmake --build build && ctest --test-dir build -L unit`.

**Demo.** `demo-qt` shows the flat, paginated, sectioned and empty-row demo lists of
`:demo-native`. It is a CMake project, not a Gradle module. On macOS with Homebrew's Qt:

```sh
./gradlew :demo-native:linkDeltalist_demoDebugSharedMacosArm64
cmake -S demo-qt -B build/demo-qt -DCMAKE_PREFIX_PATH=/opt/homebrew \
  -DDELTALIST_DEMO_LIBRARY="$PWD/demo-native/build/bin/macosArm64/deltalist_demoDebugShared/libdeltalist_demo.dylib"
cmake --build build/demo-qt
./build/demo-qt/demo-qt
```

`--self-test <dir>` drives every screen, saves screenshots to `<dir>` and exits; set
`QT_QPA_PLATFORM=offscreen` to run it without a display. `demo-qt/ci/linux-build.sh` builds and
self-tests it with Qt 6.8 in Docker.

### Delivery and ownership contracts

Mutable flat/sectioned holders and paginated sources deliver a `Reload` to each new
collector. Consecutive publications retain their mutations; a collector that misses
publications receives a reload of the latest snapshot. Producers remain bounded
and conflated. Serialize imperative writes; update callbacks execute once. Do not
apply `conflate`, dropping buffers, or `stateIn` to raw mutation deltas and assume
that their coordinates still describe each subscriber's preceding emission. For
shared immutable ordinary snapshots, apply `asDeltaList { it.key }` after the shared
snapshot flow so each subscriber computes its own history.

`lazyMap` supports both positional `LazyList` operations and owned `ItemLease`
handles. A lease pins one item until `release()`; release is idempotent and follows
the acquired cache entry through moves. A release after removal or reload cannot
evict a replacement at the same index. Acquire the successor before releasing a
previous lease when handing a mounted row to a newer snapshot.

`lazyMapItems` is the sectioned counterpart of `lazyMap`, with one cache per section
and the same leases. Each section's cache follows `Items` changes within that section and
follows its section through `Sections` insert, remove and move. `Update` re-runs the mapper
for that item's cached row only, a header `Update` keeps the section's rows, and `Reload`
clears every cache. A change that does not fit the previous emission is delivered as
`Reload`. It is not called `lazyMap` because both receivers are a `Flow` on the JVM.

`concat`, `concatSections`, `header`, `footer`, `flattenItems`, mapped `flatten`,
and `withStableIds` preserve acquisition/release. Thus `lazyMap → ifEmpty →
composition` is supported. Pure `softGet` may evaluate a mapper, but never pins a
value or requests a page. Superseded snapshots remain readable; their lifecycle
and load-request side effects are disabled. Previously acquired leases can still
be released. Normal completion of a finite source leaves its final snapshot usable.
Custom `LazyList` implementations can adopt `LeasedLazyList` for durable handles;
legacy implementations retain positional release behavior.

Platform bindings own their leases. Compose callers should use `rememberItem`
or `rememberLazyItemState`; plain reads do not install disposal hooks. Swift's
`DeltaList.acquireItem(at:)` exposes an owned handle for custom native renderers.
Generated SwiftUI rows and native collection-view bindings handle pinning during
row/cell lifetime. The UIKit and AppKit sectioned data sources lease each visible cell's
row through the snapshot instead of peeking rows on every delta, and key sections and
rows with Kotlin's `SectionedStableIds` (`sectionKey(at:)`, `itemKey(at:)`). Each section
shows its contiguous loaded prefix. When the collection view reloads (including every
delta from another Kotlin framework, whose change Swift cannot read), displaced leases are
released only after the visible cells have their rows, so a row that changes cells keeps
its object. React's sectioned hook re-pins held rows by their tracked keys, so a row that
shifts within its section keeps its object too. The lazy SwiftUI view retains slot metadata and mounted wrappers,
not an array of every generated child. Nominal keys remain the row identity;
observation follows the acquired raw object's identity.

Caching is not durable domain ownership: retain children by nominal key upstream
when drafts or selection must survive filtering, reloads, or leaving the viewport.

### Empty SwiftUI containers

For an embeddable `DeltaForEach` inside `Form` or `List`, let the mounted container
own collection. The `observing:` initializer only renders and observes rows, so an
empty list does not need an existing row to start its source:

```swift
@StateObject private var list = DeltaList<ItemViewModel>()

var body: some View {
    Form {
        DeltaForEach(model.items, observing: list) { ItemRow(model: $0) }
    }
    .task(id: ObjectIdentifier(model.items)) {
        await model.items.collect(into: list)
    }
}
```

Keep the binding instance stable until its source changes. `DeltaListView` and
`DeltaLazyListView` own concrete `List` containers and manage collection themselves.
The original self-collecting `DeltaForEach` initializer remains available for
compatible custom containers; use `observing:` in row-resolving containers.

### Partial grouping

Both `groupBy` overloads group only the **contiguous loaded prefix**. Given
`[Present(A), NotLoaded, Present(B)]`, only `A` participates. Group counts and mapped
headers describe that partial projection. Filling the gap includes the newly
contiguous values; grouping never requests the missing page. The `flatten` footer
mapper likewise receives the section's loaded prefix.

Use fully loaded collections for authoritative groups/counts. Group domain data
before constructing expensive row objects, then lazily map each section's rows with
`lazyMapItems`, so rows are built only when a binding shows them:

```kotlin
val connections: SectionedDeltaList<Header, ConnectionRow> = entries
    .filterItemsDynamic(matches)
    .groupBy(keySelector = { it.category }, headerMapper = { category, _ -> headerOf(category) })
    .lazyMapItems { entry -> ConnectionRow(entry) }
```

`groupBy` follows upstream mutations into the groups and emits one `SectionedChange`
per emission:

| Upstream edit | Emitted change |
|---|---|
| Groups appear or disappear, and every other group keeps its items and order | `Sections` with `Remove` and `Insert` |
| Edits confined to one group, with the group keys unchanged | `Items(section, …)` in that section's coordinates |
| A mapped header changes while its group's items do not | `Sections` with `Update` |
| Nothing in the projection changes (for example, only unloaded positions) | an empty `Sections` |
| Anything else | `Reload` |

`Reload` covers upstream reloads, groups changing order, edits in several groups, and a
group appearing or disappearing while another group's items change. Moving the only item
of one group into another group is such a case, because it removes a section and changes
another in one emission. Items are matched by position through the upstream mutations,
never by equality, so `SectionedStableIds` and `lazyMapItems` caches survive every change
except `Reload`.

### Native lifecycle tests

`apple-tests` hosts the shipped Swift runtime on iOS and macOS and consumes a
separately exported Kotlin demo fixture. Tests cover cancellation, empty containers,
row observation, pinning, and the cross-framework acquisition ABI. Xcode and
[XcodeGen](https://github.com/yonaskolb/XcodeGen) are required; generated projects
and results stay under the ignored `apple-tests/build` directory.

```sh
apple-tests/run-tests.sh macos
DELTALIST_IOS_DESTINATION='platform=iOS Simulator,id=<UDID>' apple-tests/run-tests.sh ios
```

Validation uses project dependencies and local framework outputs. It does not
publish artifacts, alter Maven Local, or release applications. Never replace the
published bytes of an existing version; use a new version for any later release.
