# Sadk.Lua: our fork of MoonSharp

MoonSharp's interpreter as source, for the remake's Lua runtime (`docs/remake/lua.md` §2.1; the
maintainer's decision of 2026-10-15). Every change against upstream is listed here with its reason; in the code each
one is marked `Sadk.Lua fork`.

## Upstream

- https://github.com/moonsharp-devs/moonsharp, tag `v2.0.0.0` (commit `3154416`, "RC for 2.0.0.0"), the release the
  MoonSharp 2.0.0 NuGet package was built from; `src/MoonSharp.Interpreter` only.
- License: the 3-clause BSD license in `LICENSE`, kept as upstream ships it (the MoonSharp NuGet page and lua.md
  §2.1 say MIT; the repository's text is BSD-3, whose conditions are: keep the copyright notice and the license text
  with the source and with binaries' documentation, and do not use the authors' names for endorsement). Parts of the
  string library come from KopiLua (MIT).
- Namespaces unchanged (`MoonSharp.Interpreter...`); the assembly is `Sadk.Lua`. The fork's own files are in `Sadk/`.

## Build

- The repository's framework (`SadkTargetFramework`, `net10.0`) and no other: no `#if` for a platform is left.
- `Nullable` and implicit usings off: the code predates both. It builds without warnings; no `NoWarn` list.
- `InternalsVisibleTo("Sadk.Tests")`.

## Not carried

The fork carries the language, its virtual machine and the libraries the remake's states open (lua.md §2.4). The rest of
upstream is left out:

| Left out | Why |
|---|---|
| the other upstream projects (`MoonSharp.RemoteDebugger`, `MoonSharp.VsCodeDebugger`, `MoonSharp.Hardwire`, tests, tools), `Properties/AssemblyInfo.cs`, `_Projects/`, the `.diagsession` file | never imported; the SDK project generates the assembly info |
| `REPL/`, `SyntaxErrorException.IsPrematureStreamTermination`, `AsyncExtensions.cs` | an interactive console and `Task` wrappers |
| the `io`, `os`, `debug`, `json`, `bit32`, `dynamic` and `load` modules (`CoreLib/`), `package`, `_MOONSHARP`, `math.random` / `randomseed`, `string.unicode` / `startsWith` / `endsWith` / `contains` / `dump` | no state may have them (lua.md §2.4), or the engine writes its own (`load`, the random numbers) |
| `Loaders/`, `Platforms/`, `Compatibility/`, `Script.LoadFile` / `DoFile` / `LoadStream` / `RequireModule`, the standard streams | a script gets its text from the engine, which reads the virtual file system; the interpreter opens no file and has one platform |
| `Serialization/` (tables as Lua source, JSON) | no caller; saves have their own format |
| the binding of .NET objects by reflection (`Interop/` but `IUserDataDescriptor` and `LuaStateInterop/`; the converters; `UserData.RegisterType`; delegates to and from closures; coroutines as enumerators) | the bindings are callbacks over `DynValue` (`LuaBinder`), and a script must not reach a .NET object by its members. `UserData` stays as an object with a descriptor written by hand, `DynValue.FromObject` as a list of the plain types |
| the debugger hook (`IDebugger`, `Processor_Debugger.cs`, breakpoints, the `Debug` instruction) and the performance counters (`Diagnostics/`) | no debugger is attached to a state; without them the loop asks for none at each instruction |
| dynamic expressions (`DynamicExpression`, `Expression.Eval`) | a second evaluator of the language beside the VM, for the debugger's watches and the `dynamic` module |
| precompiled chunks (`IO/`, `Processor_BinaryDump.cs`, `Script.Dump`, the `Meta` instruction) | no state loads bytecode, which is not checked; a dumped chunk is a syntax error like any other text |
| the flag for a method call of a CLR function (`ColonOperatorClrCallbackBehaviour`, `ThisCall`) | it had meaning for userdata bound by reflection only |

## Changes

### 1. Number model (lua.md §2.5)

The original runs its scripts with the x87 precision control at 24 bits: every arithmetic result is the exact result
rounded once to a 24-bit significand, with the double's exponent range, stored as a double.

- `Sadk/NumberModel.cs`: `NumberModel { Double, Single24 }` and `LuaArithmetic` with `Add`, `Sub`, `Mul`, `Div`,
  `Mod`, `Pow` and `Round24`. Each operation computes the double result and the sign of its exact error (two-sum for
  `+` and `−`, `Math.FusedMultiplyAdd` for `*` and for the remainder of `/`); `Round24` rounds to nearest even on the
  24-bit grid and settles a double result that lies exactly on a float midpoint by that sign, so the rounding is the
  single rounding of the exact result. A plain `(float)(a * b)` rounds twice and differs there. Double subnormals are
  returned unchanged; overflow goes to infinity.
- NaN: `LuaArithmetic.Settle` gives every operation and every function of `math` the x86's NaN (sign set) where the operands are
  numbers, and passes a NaN operand on; ARM processors make one without the sign, which `tostring` shows.
- `ScriptOptions.NumberModel` (copied from the defaults like the other options): `Double` by default, as upstream;
  the remake's states choose `Single24`.
- The VM instructions `ExecAdd`, `ExecSub`, `ExecMul`, `ExecDiv`, `ExecMod`, `ExecPower`, and the
  numeric `for` step (`ExecIncr`) go through `LuaArithmetic`. Unary minus (`ExecNeg`) is exact and unchanged. Literals are not rounded (the original's `strtod`
  gives doubles).
- `%`: the floored modulo taken exactly (`fmod`, then `+ b` when the signs differ, rounded once), Lua 5.3's definition
  of what 5.2 computes as `a - floor(a/b)*b`. Upstream used `Math.IEEERemainder(a, b)` plus `b` when negative, which
  is wrong for a negative divisor (`5 % -3` gave −4). Lua 5.0 has no `%`; the converter rejects it, so only `remake-1`
  scripts reach it.
- `^`: `Math.Pow`, rounded once. `Math.Pow` is not correctly rounded, so no exact error term exists; a result exactly
  on a float midpoint goes to even. Whether the original's `pow` (the C runtime's, through the global `__pow`) ran on
  the x87 at 24 bits or on SSE2 at double precision is open.

### 2. Numeric `for` as Lua runs it

- New instruction `ForPrep` (Lua's FORPREP): the loop starts at `(start − step) + step`, both under the number model,
  as Lua 5.0 and 5.2 compute it; under `Single24` a fractional start comes out rounded to 24 bits, as in the original.
  Upstream started at `start` itself.
- The three expressions are evaluated in Lua's order, start, limit, step (upstream: limit, step, start); two `Swap`
  instructions give the VM its stack layout. Side effects in loop bounds happen in the original's order.

### 3. Number ↔ string without culture (lua.md §2.5)

- `Sadk/LuaNumberFormat.cs`: `Format` is `%.14g` as the original's MSVC 2005 runtime writes it: 14 significant
  digits, integers without a decimal point, three exponent digits (`1e+015`, `1e-005`), `-0`, `1.#INF`, `-1.#INF`,
  `-1.#IND` / `1.#QNAN`. The digits come from .NET's exact `"G14"`; an exact decimal tie at the 15th digit goes to even
  there, where the MSVC runtime may round it up (values of 24 significant bits never reach one).
  `TryParse` is Lua 5.0's `luaO_str2d` over the MSVC `strtod`: decimal only, white space around, nothing else.
- `DynValue.ToString` (numbers, which `tostring` and `print` use) and `DynValue.CastToString` (every `..`, string
  arguments; upstream used the **current culture**, so a German Windows printed `20,4`) format with
  `LuaNumberFormat.Format`; booleans without `ToLower()`.
- `DynValue.CastToNumber` (arithmetic on strings) and `tonumber` parse with `LuaNumberFormat.TryParse` (upstream
  `NumberStyles.Any` took `"1,000"`, `"(5)"`, `"Infinity"`).
- String comparison (`<`, `<=` in the VM, `table.sort`'s default) by ordinal, as C's
  `strcmp` / `strcoll` in the "C" locale; upstream's `string.CompareTo` used the culture's collation, which differs
  between cultures and between Windows (NLS) and Linux (ICU), so peers could sort differently.
- `string.lower` / `string.upper` change only A–Z (`Sadk/LuaCType.cs`), as C's `tolower` in the "C" locale; upstream's
  `ToLower()` / `ToUpper()` depended on the culture (Turkish `I`).

### 4. `tostring` of tables and functions (lua.md §2.1)

`RefIdObject` keeps a number per object, assigned from its script's counter (`Script.NextObjectNumber`) the first time
the script turns it into a string, and kept for the object's life: `table: 00000001`, in the shape of MSVC's `%p` in
Lua 5.0. `DynValue.ToPrintString(Script)` uses it; `tostring` and `print` (`CallbackArguments.AsStringUsingMeta`)
pass their script, and an object owned by a script (table, closure, coroutine) uses its owner otherwise. Upstream
printed `ReferenceID`, a process-wide counter of every object ever created, so the text depended on everything else
the process had done.

### 5. Error locations (lua.md §2.7)

- A CLR function's `ScriptExecutionContext.CallingLocation` is the calling instruction's location. Upstream took the
  instruction after the call (the return address), so `print` and the bindings saw the next line or none. Errors were
  already decorated with the right line (`FillDebugData` steps back one instruction).
- The remake's states set `ScriptOptions.UseLuaErrorLocations`, so messages read `chunk:line: message`. The
  converter keeps every line on its line (lua.md §3.2), so these are the original's line numbers. Unknown string
  escapes are the converter's job; MoonSharp's lexer still rejects them, with the token's line.

### 6. Tables

- Table constructors compile their fields in source order, which is Lua's evaluation order and becomes the table's
  insertion order; upstream compiled all named fields first, then the positional ones. Only a call in the very last
  field expands to all its values (upstream: the last positional field, even with named fields after it, so
  `{f(), x = 1}` kept all of `f`'s results).
- `Table.CollectDeadKeys` takes the next node before removing a dead one. Upstream read `node.Next` after
  `LinkedList.Remove`, which clears it, so each collection removed only the first removed key; the others kept their
  slot (a key assigned again came back at its old position) and a table with many removals grew for ever.
- Iteration order, checked: one `LinkedList<TablePair>` holds every entry of every key type in insertion order;
  `pairs` / `next` walk it. Assigning to an existing key keeps its position; a key set to nil keeps its entry (so
  traversal while clearing works) until the next insertion of a new key collects the dead entries, after which the key
  is appended at the end if it comes back. The dictionaries behind the list only find nodes, so .NET's per-process
  string hashing never shows. (Lua 5.0's own order is its hash order, which no shipped script depends on, lua.md
  §8.4.)

### 7. `setfenv` support

`Closure.DetachUpvalue(idx, value)` gives one closure its own cell for an upvalue. The `original` profile's
`setfenv(f, t)` uses it on `_ENV`: in Lua 5.0 the environment belongs to the function, while MoonSharp's functions of
one chunk share one `_ENV` cell.

### 8. Shared values, reused call frames

Upstream's `DynValue` is at once a value and a variable: a local, an upvalue and a loop counter are changed in place, so
every read of a local, an upvalue or a table field made a copy, and every call made a frame, an array of locals, an
argument list and a context. A map script's `onLogicTick` runs every tick, and in the campaign that was 90 to 200 KB of
garbage a tick, nearly all of what the simulation allocated.

- **A `DynValue` never changes after its creation.** `Assign`, `AssignNumber`, `Clone`, `AsReadOnly`, `ReadOnly` and
  `ReferenceID` are gone, so nothing can change a value that somebody else holds. Reads of locals, upvalues and table
  fields give the value itself. `NewBoolean` and `NewNil` give the shared `True`, `False` and `Nil`, `NewNumber` a shared
  value for the integers from −128 to 1023 (not for −0, which prints and divides differently). The numeric `for` puts a
  new number on the stack instead of counting in the old one (`ExecIncr`).
- **A variable is a slot of its call frame**, and a cell (`UpvalueCell`) once a closure captures it: the frame and every
  closure that captured it hold the same cell. The end of a block clears slots and cells (`Clean`), so each run of a
  loop's body has variables of its own, as before. A variable captured before its first assignment is linked too
  (upstream left the closure an empty upvalue). `Closure.SetUpvalue` replaces `GetUpvalue(i).Assign(v)`.
- `==` on two references to the same value is true without a comparison, except for a NaN, which now meets itself there.
- **Call frames are kept per depth** (`CallStack`): with the array of locals, and for a CLR function with the
  `ScriptExecutionContext`, the `CallbackArguments` and the slice of the stack behind them. The depth limit is upstream's;
  frames deeper than 1,024 are not kept. A CLR function's context and argument list are therefore **valid during its call
  only**: a function that keeps its arguments takes `CallbackArguments.GetArray()` (the remake's bindings get such an
  array of their own, `LuaBinder`). `ExecRet` reads the popped frame before a tail call uses it again.
- `ExecArgs` moves the arguments from the stack into the locals without a list of them.
- `pairs` and `ipairs` return the script's one iterator function each, as Lua does, instead of a new one per call. The new
  instruction `IterStep` is the generic `for`'s call: it steps through these two itself, with one tuple for every step
  (the loop's next instructions take its values and drop it), and calls any other iterator as before.

`SharedValueTests` keeps the language's side (it gave the same results on the interpreter before the change, but for a NaN
read twice from a table) and an upper bound for a tick's bytes. The eleven campaign maps end 20,000 ticks with the state
hashes they had.
