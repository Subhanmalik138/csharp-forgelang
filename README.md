# ForgeLang — Bytecode Compiler & VM in C#

A small dynamically-typed language built end to end with zero dependencies:
hand-written lexer and recursive-descent parser, a constant-folding
optimizer, a static analyzer, a single-pass bytecode compiler with proper
closures, and a stack-based virtual machine. It runs scripts, offers a REPL
with persistent globals, and can disassemble any program to bytecode.

```forge
fn makeCounter(start) {
  let count = start;
  return fn() { count += 1; return count; };
}
let next = makeCounter(41);
print("counter:", next(), next());   // counter: 42 43

let squares = [1, 2, 3, 4, 5];
print(squares[-1], len(squares));    // 5 5
```

## Run it

```bash
dotnet run --project src/ForgeLang.Cli -- demo
dotnet run --project src/ForgeLang.Cli -- run samples/fib.fg
dotnet run --project src/ForgeLang.Cli -- repl
dotnet run --project src/ForgeLang.Cli -- check samples/data.fg
dotnet run --project src/ForgeLang.Cli -- disasm samples/closures.fg
```

Exit codes: `0` success, `1` compile/runtime error, `2` usage error.

## The language

- **Values:** `nil`, booleans, numbers (doubles), strings, arrays, maps,
  first-class functions. Only `nil` and `false` are falsy — `0` and `""`
  are truthy.
- **Variables:** `let` with block scoping and shadowing; assignment is an
  expression; compound assignment (`+=`, `-=`, `*=`, `/=`) works on
  variables and indexed targets (`xs[i] += 1` evaluates the target once).
- **Control flow:** `if`/`else`, `while`, C-style `for`, `break`, `continue`,
  ternary `cond ? a : b`, short-circuit `&&`/`||` (also `and`/`or`/`not`).
- **Functions:** declarations and anonymous `fn` expressions, recursion,
  closures that capture variables by reference — each loop iteration gets a
  fresh binding for variables declared in the body.
- **Strings:** escapes (`\n`, `\t`, `\uXXXX`, …) and interpolation:
  `"fib(${n}) = ${fib(n)}"`. `+` concatenates when either side is a string.
- **Arrays & maps:** literals `[1, 2, 3]`, `{name: "Ada"}`; negative indexes
  count from the end; missing map keys read as `nil`; arrays concatenate
  with `+`.
- **Built-ins:** `print`, `clock`, `len`, `type`, `str`, `num`, `push`,
  `pop`, `keys`, `has`, `assert`, `floor`, `ceil`, `abs`, `sqrt`, `round`,
  `pow`, `min`, `max`.

## How it works

```
source ──▶ Lexer ──▶ Parser (AST) ──▶ Analyzer (warnings)
                              └───▶ Optimizer (constant folding)
                              └───▶ Compiler ──▶ bytecode Chunk ──▶ VM
```

Design decisions worth noting:

- **Locals are stack slots.** Call frames share one value stack; a frame's
  slot 0 is the closure itself and parameters/locals follow. There is no
  separate environment chain at runtime.
- **Upvalues, not copied captures.** A captured local starts as a pointer
  into the stack; when its scope exits, the VM "closes" it over a heap
  value, so closures outlive their defining scope and still share state.
  Open upvalues are kept in a list sorted by stack index so closing a
  scope is a walk from the head.
- **Single-pass compilation.** The compiler resolves locals and upvalues
  while emitting bytecode — nested functions compile through child
  compilers chained to their enclosing compiler, which is exactly how
  upvalue resolution walks outward. `>=`/`<=` compile to negated `<`/`>`
  so the VM needs fewer opcodes.
- **Loop layout.** `for` compiles to condition → jump-to-body → increment →
  loop-back → body, so `continue` lands on the increment and `break` pops
  block locals (closing captured ones) before jumping out.
- **The optimizer only folds what cannot fail.** `1 + 2 * 3` becomes `3`
  at compile time, but `1 / 0` stays a runtime error with a line number,
  and short-circuit folds never drop a side effect.
- **Errors carry lines and traces.** Every bytecode byte remembers its
  source line, so runtime errors print a Forge-level stack trace
  (`at fib (line 3)`), and `check` reports unused variables, unreachable
  code, and shadowing before anything runs.

## Project layout

```
src/ForgeLang.Core/   Lexer, Parser, Ast, Analyzer, Optimizer,
                      Compiler, Chunk, Disassembler, Vm, Natives
src/ForgeLang.Cli/    run / repl / check / disasm / demo
tests/ForgeLang.Tests/ xUnit suite (language, errors, optimizer, analyzer)
samples/              fib.fg, closures.fg, data.fg
```

## Tests

```bash
dotnet test
```

The suite covers expression semantics, scoping, closures and nested
upvalues, loop-capture freshness, arrays/maps, short-circuiting, runtime
and compile errors with stack traces, constant folding (including that
division by zero is *not* folded), analyzer warnings, and the disassembler.

## Tech stack

C# / .NET 8, no third-party runtime dependencies. xUnit for tests.
