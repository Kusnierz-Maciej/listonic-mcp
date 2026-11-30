# MCP tools reference

All tools take Listonic ids as strings. Tools that act on a list also take `listName` (and item tools a
`confirmName` per item): those are **not sent to the API**. They only make the client's permission prompt
readable ("delete *mleko* from *Zakupy*"), so the user can confirm the right target.

Annotations: **R** = read-only, **D** = destructive, **I** = idempotent. Clients use these hints to
auto-approve reads and to prompt before deletes.

Errors come back as a tool error with a plain message, e.g. *"Listonic couldn't find that list or item
(HTTP 404)…"* or, when the stored password no longer works, *"Listonic rejected the account's sign-in…
Reconnect this Listonic connector…"*.

## Calls to Listonic per tool

Every call counts against the client-side rate limit (by default a burst of 15, then 2 per second; extra calls wait).

| Tool | Calls | |
|---|---|---|
| `get_lists` | 1 | |
| `get_items` | 1 (+1 when empty) | the extra call tells an empty list from an unknown id |
| `add_items` | 3 | read the list, **one batch add for all items**, read again to report the new rows (the batch answer has no ids) |
| `edit_items` | N + 1 | one update per item (Listonic has no batch update), then a re-read |
| `delete_items` | 2 (+2 rarely) | read the list, **one batch delete** for the ids on it; if an item vanished meanwhile, a re-read and one retry |
| `create_list`, `delete_list` | 1 | |
| `rename_list` | 3 | check the list exists, rename, read the stored name back |

## `get_lists` — R, I

Every list the account can access (own and shared).

**Output** — one line per list:

```
[123456] Zakupy (private) - 3 unchecked
[234567] Wspólna (shared) - 7 unchecked
```

## `get_items` — R, I

| Input | |
|---|---|
| `listId` | from `get_lists` |
| `listName` | the list's name, for the permission prompt |

**Output** — unchecked (still to buy) first, then checked; quantity in brackets, a zero amount hidden:

```
[ ] [9001] mleko (2 l)
[ ] [9002] masło
[x] [9003] chleb
```

`List is empty.` when there are no items. A wrong `listId` gives a "couldn't find that list" error rather
than an empty list (Listonic itself answers `200 []` for unknown ids, so the tool re-checks the list).

## `add_items`

| Input | |
|---|---|
| `listId`, `listName` | target list |
| `items[]` | `{ name, amount?, unit? }` — product name only in `name` (user's language), number in `amount`, free-text `unit` (`kg`, `l`, `szt.`) |

New items start unchecked. All items go to Listonic in **one call**; its answer has no ids, so the tool re-reads the
list and reports the rows that weren't there before. The model is told to check `get_items` first and untick or
update an existing row instead of creating a duplicate.

**Output**: the added items in `get_items` format. Two other replies:

- `Added N item(s).` — the batch succeeded but the re-read found none of the new rows (e.g. removed elsewhere in the
  meantime); the tool description tells the model to call `get_items` to see the list.
- `No items added.` — `items` was empty; nothing is sent.

## `edit_items` — I

| Input | |
|---|---|
| `listId`, `listName` | target list |
| `items[]` | `{ itemId, confirmName, isChecked?, name?, amount?, unit? }` — only the fields to change; `amount: 0` + `unit: ""` clears the quantity |

Tick off (`isChecked: true` — "I bought X"), untick, rename, change quantity. **Output**: the updated
items in `get_items` format. Two other replies:

- `Updated N item(s).` — the updates went through but the re-read found none of the edited rows (e.g. deleted
  elsewhere in the meantime); the model is told to call `get_items`.
- `No items edited.` — `items` was empty; nothing is sent.

## `delete_items` — D

| Input | |
|---|---|
| `listId`, `listName` | target list |
| `items[]` | `{ itemId, confirmName }` |

Permanent, in **one call** for all ids that are on the list. **Output**: the deleted items in `get_items` format. Ids
that aren't on the list are not sent (Listonic's batch delete refuses the whole batch for one unknown id; its
single delete would claim it deleted) and are listed separately; an item deleted elsewhere in the meantime is listed
there too (the tool re-reads and retries once):

```
[ ] [9001] mleko
Not on this list (nothing deleted; call get_items for current ids):
[9999] chleb
```

When none of the ids is on the list, the first line is `No items deleted.` and the missing ids follow as above.

## `create_list`

| Input | |
|---|---|
| `name` | name of the new list |

Creates an empty, private list. **Output**: `[345678] Weekend (private) - 0 unchecked`. The model is told
to check `get_lists` first and not create a duplicate.

## `rename_list` — I

| Input | |
|---|---|
| `listId`, `listName` | the list and its **current** name |
| `name` | the new name |

**Output**: `List 123456 renamed to "Zakupy na weekend".` — the name as Listonic stored it (read back after the
rename). On a shared list everyone sees the new name.
A wrong `listId` gives a "couldn't find that list" error (Listonic itself accepts renames of unknown ids).

## `delete_list` — D

| Input | |
|---|---|
| `listId`, `listName` | target list |

Moves the list to the Listonic trash (restorable in the app; through the API it is gone). On a shared list
it disappears for everyone. A wrong `listId` gives a "couldn't find that list" error.
**Output**: `List 123456 moved to trash.` The model is told to confirm with the user first.

## Prompts

User-invoked only (slash commands / "+" menu) — the model never runs them by itself. Each returns one user
message with the steps and tools to use, ending with: *"These are default steps: if I have my own instructions
or a skill for Listonic shopping lists, follow those preferences instead."* The `list` argument of every prompt
autocompletes from the account's list names (`completion/complete`). Disable all with `Prompts__Enabled=false`.

| Prompt | Arguments | Steps |
|---|---|---|
| `what_to_buy` | `list` | get_lists → get_items → unchecked items only, count of bought ones |
| `quick_add` | `list`, `items` (free text) | split into name/amount/unit; checked duplicate → untick + amount, unchecked duplicate → ask, else add; one add_items + at most one edit_items |
| `bought` | `list`, `items` (optional) | tick matching unchecked rows (all of a shared name) via one edit_items; never deletes; empty `items` = everything, after confirming |
| `clear_bought` | `list` | count + list the checked items, confirm, then one delete_items for checked items only |
| `share_as_text` | `list` | read-only; list name + `- name (quantity)` lines for unchecked items |

## Not supported

Moving items between lists (add to one + delete from the other), categories, notes on items.
