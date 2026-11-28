<p align="center">
  <a href="https://github.com/emanuelpeg/SSharp">
    <img src="./assets/ssharp.jpeg" alt="SSharp Logo" width="180" />
  </a>
</p>

<h1 align="center">SSharp</h1>

<p align="center">
  <strong>Functional Programming for the CLR</strong><br>
  <em>Statically-typed • Expression-based • Transpiles to idiomatic C#</em>
</p>

<p align="center">
  <a href="https://github.com/emanuelpeg/SSharp/blob/main/LICENSE"><img src="https://img.shields.io/badge/License-MIT-blue.svg" alt="License: MIT"></a>
  <a href="https://dotnet.microsoft.com/download"><img src="https://img.shields.io/badge/.NET-10.0-purple.svg" alt=".NET 10.0"></a>
  <a href="SSharp.Spec/"><img src="https://img.shields.io/badge/Spec_Tests-59%20passing-brightgreen.svg" alt="Spec Tests"></a>
</p>

---

**SSharp** is a statically-typed, expression-based functional language that transpiles to C# and runs on the .NET runtime. Inspired by the functional subset of Scala, SSharp features algebraic data types, pattern matching, immutable bindings, and higher-order functions — all compiled down to idiomatic C# records and switch expressions.

---

## Features

- **Immutable bindings** with `val`
- **Native Algebraic Data Types (`data`)** — concise sum types without OO inheritance (`data Shape = Circle(radius: Double) | Rectangle(width: Double, height: Double) | Dot`) plus automatic pure field selector functions (`radius(shape)`)
- **Type Aliases (`type`)** — transparent type synonyms for higher-order functions, tuples, and types with parameterization (`type Predicate[A] = A => Boolean`, `type Point = (Double, Double)`)
- **First-class functions** and lambdas (including support for **multiple parameter lists** and **partial application / currying**)
- **Function Composition (`.` operator & `compose`)** — Haskell-style point-free mathematical function composition `(f . g)(x) = f(g(x))` and `compose(f, g)` combinator
- **Pipe operator (`|>`)** — forward data flow and composition without nested function calls or OO method chains
- **N-ary Tuples (`(a, b, ...)`)** — native literal syntax for heterogeneous tuples (`Tuple2` to `Tuple8`), type annotations `(T1, T2, ...)`, positional access (`t._1`, `t._2`), and pattern matching deconstruction
- **For-Comprehensions** — syntactic sugar for monadic pipelines (`for { x <- xs; y <- ys; if cond } yield expr`), desugared directly into pure calls to Prelude free functions (`flatMap`, `map`, `filter`)
- **Pattern matching** with `match`/`case` (including constructor, literal, identifier, wildcard, tuple, infix list `head::tail` patterns, **pattern guards (`if`)**, and **as-patterns (`@`)**)
- **List Construction** via `List(1, 2, 3)` factory or right-associative cons syntax `1 :: 2 :: 3 :: Nil` (where `Nil` is the empty list)
- **Expression-based** syntax — everything is an expression, including `if` and blocks `{ }`
- **Generic functions** and data types with **covariance (`+T`) and contravariance (`-T`)** — Scala-style variance annotations
- **Recursive functions** (including **tail-call optimization** via `@tailrec` compilation to imperative loops)
- **Built-in types**: `Int`, `Double`, `String`, `Boolean`, `Unit`
- **Runtime library & Functional Prelude**: `List[A]`, `Option[A]`, `Either[L, R]`, `Set[A]`, `Map[K, V]`, `Tuple2`–`Tuple8`, pure higher-order free functions (`map`, `filter`, `take`, `drop`, `foldLeft`, `sum`), and standard `print`/`println`/`readLine`
- **Stateless Eval API** — REST (`POST /api/eval`) & gRPC (`ssharp.EvalService/Eval`) with automatic `typeInfo` resolution
- **Rust-style compiler diagnostics** — informative formatting pinpointing file, line, and column for errors
- **Transpiles to C#** — output is clean, human-readable C# source code

---

## Project Structure

```
SSharp/
├── SSharp.Compiler/     # Lexer, Parser, TypeChecker, CodeGenerator
├── SSharp.Runtime/      # Runtime library (List, Option, Either, Set, Map, Tuple2-Tuple8, Unit, Predef)
├── SSharp.Backend/      # Roslyn-based in-memory evaluator & .NET assembly compiler
├── SSharp.Api/          # REST (POST /api/eval) & gRPC Evaluation API
├── SSharp.Repl/         # Stateful REPL session engine
├── SSharp.CLI/          # Command-line compiler driver
├── SSharp.Spec/         # Language specification test suite (59 verified FP cases)
├── SSharp.Tests/        # Unit tests for compiler, transpiler & API
├── Sample/              # Sample programs (hello.ss, pipe.ss, tuples.ss, guards.ss, for_comprehension.ss, collections.ss, etc.)
└── vscode-ssharp/       # VS Code extension for syntax highlighting (.ss, .ssharp)
```

> 📖 **Language Specification**: For a detailed breakdown of all language features under test and their functional programming motivations, see the [**SSharp.Spec README**](SSharp.Spec/README.md) ([Spanish version](SSharp.Spec/README_es.md)).

---

## Getting Started

### Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download)

### Building

```sh
dotnet build
```

### Running Tests

Run all unit and specification tests across the solution:

```sh
dotnet test
```

To run only the language specification test suite:

```sh
dotnet test SSharp.Spec\SSharp.Spec.csproj
```

---

## Compiling SSharp Programs

Use `SSharp.CLI` to compile a `.ss` source file:

```sh
dotnet run --project SSharp.CLI -- <input.ss> [options]
```

| Option | Description |
|--------|-------------|
| `-o <file.cs>` | Output path for the generated C# file (default: `<input>.cs`) |
| `-c`, `--compile` | Also compile the C# to a runnable .NET assembly (`.dll`) |
| `-r`, `--run` | Transpile, compile to a runnable assembly, and execute it immediately |
| `--out-dll <file.dll>` | Output path for the compiled assembly (default: `<input>.dll`) |
| `--runtime-dll <path>` | Explicit path to `SSharp.Runtime.dll` (auto-discovered by default) |

**Step 1 — Transpile to C# only:**
```sh
dotnet run --project SSharp.CLI -- hello.ss
# → hello.cs
```

**Step 2 — Transpile and compile to a .NET executable:**
```sh
dotnet run --project SSharp.CLI -- hello.ss -c
# → hello.cs  (C# source)
# → hello.dll (runnable assembly)

dotnet hello.dll
```

**Step 3 — Transpile, compile, and run immediately:**
```sh
dotnet run --project SSharp.CLI -- hello.ss -r
# → hello.cs  (C# source)
# → hello.dll (runnable assembly)
# → Runs the compiled program directly
```

### Compiler Diagnostics

SSharp features Rust-like diagnostic error reporting to make debugging compilation issues straightforward, indicating the error category, targeting the exact file, line, and column, displaying a code preview with carets, and offering helpful fix suggestions:

```text
error[type]: Type mismatch: Val 'x' expected Int, but got String.
  --> Sample\error_test.ss:1:15
   |
 1 | val x: Int = "hello";
   |               ^^^^^^^
   |
   = help: Ensure the expression type matches the declared type. You may need to change the declared type or convert the expression.
```

---

## Interactive REPL

SSharp includes an interactive REPL (Read-Eval-Print Loop) for executing code snippets and testing expressions statefully.

To start the REPL, run:

```sh
dotnet run --project SSharp.CLI -- repl
```

### Example

```text
ssharp> 2 + 2
res0 = 4 : Int

ssharp> val name = "SSharp"
name = "SSharp" : String

ssharp> List(1, 2, 3)
res1 = List(1, 2, 3) : List[Int]
```

### REPL Commands

| Command | Description |
|---------|-------------|
| `:help`, `:h` | Show available REPL commands |
| `:quit`, `:q` | Exit the REPL session |
| `:reset` | Clear accumulated session context and bindings |
| `:ctx`, `:context` | Display accumulated session code context |

### Multi-line Input

Opening a block with `{` enters multi-line mode. The session accumulates code until all open braces are closed before evaluating.

---

## Language Guide

### Values

```scala
val x: Int = 42
val message = "Hello, World!"
```

### Lazy Values

Lazy values are declared with the `lazy val` modifier. They are evaluated only when first accessed, and their result is cached (memoized) for subsequent reads:

```scala
lazy val x: Int = {
    println("Evaluating x!")
    10 + 20
}

println("Before accessing x")
println(x) // Prints "Evaluating x!" then "30"
println(x) // Prints only "30" (value is cached)
```

### Functions

```scala
def add(a: Int, b: Int): Int = a + b

def greet(name: String): String = "Hello, " + name
```

SSharp also supports functions with **multiple parameter lists** (currying) and **partial application**:

```scala
// Function with multiple parameter lists
def sum(x: Int)(y: Int): Int = x + y

// Partial application (returns a function of type: Int => Int)
val add2 = sum(2)
```

### Lambdas

```scala
val double = (x: Int) => x * 2

val apply = (f: Int => Int, x: Int) => f(x)
```

### If Expressions

```scala
val abs: Int = if (x < 0) -x else x
```

### Block Expressions

```scala
val result: Int = {
    val a = 10
    val b = 20
    a + b
}
```

### Native Algebraic Data Types (`data`)

SSharp provides native syntax for defining Algebraic Data Types (Sum Types) without object-oriented ceremony (`sealed trait`, `extends`). Each constructor with parameters also generates pure, free field selector functions (`radius(shape)`, `width(shape)`):

```scala
// Native ADT definition:
data Shape = Circle(radius: Double) | Rectangle(width: Double, height: Double) | Dot

// Constructing values:
val c: Shape = Circle(10.0)
val r: Shape = Rectangle(4.0, 5.0)
val d: Shape = Dot

// Pure selector functions (no dot notation):
val rad = radius(c) // 10.0
val w   = width(r)  // 4.0
```


### Pattern Matching

```scala
def area(s: Shape): Double = s match {
    case Circle(r)          => 3.14159 * r * r
    case Rectangle(w, h)    => w * h
    case EmptyShape         => 0.0
}
```

#### Pattern Guards (`if`) and As-Patterns (`@`)

SSharp supports pattern guards (`if <condition>`) to refine matches without nesting conditionals in case bodies, as well as **As-Patterns** (`name @ pattern`) to simultaneously bind both the entire structure and its deconstructed parts:

```scala
// Pattern Guards with 'if':
def evaluar(n: Int): String = n match {
    case x if x < 0      => "Negativo"
    case 0               => "Cero"
    case x if x % 2 == 0 => "Positivo par"
    case _               => "Positivo impar"
}

// As-Patterns (@) to bind both the whole structure and its inner elements:
def duplicateHead(l: List[Int]): List[Int] = l match {
    case Nil                 => Nil
    case original @ (h :: _) => h :: original
}
```

### Recursive Functions

Standard recursion is supported:

```scala
def factorial(n: Int): Int =
    if (n <= 1) 1 else n * factorial(n - 1)
```

For tail-recursive functions, you can add the `@tailrec` annotation. The compiler will validate that the function is indeed tail-recursive and compile it into an optimized, stack-safe imperative loop in C#:

```scala
@tailrec
def len[T](l: List[T])(default : Int): Int = l match {
    case Nil => default
    case head::tail => len(tail, default + 1)
}
```

### Working with Lists

SSharp includes built-in support for constructing lists using the `List(...)` factory or right-associative cons operator (`1 :: 2 :: 3 :: Nil`), and matching elements using infix `head::tail` patterns:

```scala
import "SSharp.Runtime"

// Construction using List(...) factory
val listA = List(1, 2, 3)

// Construction using right-associative cons operator (::) and Nil
val listB = 1 :: 2 :: 3 :: Nil

// Matching with infix cons (::) operator
def length[A](list: List[A]): Int = list match {
    case Nil        => 0
    case head::tail => 1 + length(tail)
}
```

### Composition & Pipe Operator (`|>`)

In accordance with SSharp's *Pure Functions & Data First* philosophy, operations over collections and values are pure free functions rather than object-oriented instance methods. The forward pipe operator (`|>`) allows chaining transformations cleanly from left to right without excessive nesting:

```scala
def isEven(n: Int): Boolean = n % 2 == 0
def doubleIt(n: Int): Int = n * 2

val xs = List(1, 2, 3, 4, 5, 6, 7, 8, 9, 10)

val resultado = xs
    |> filter(isEven)
    |> map(doubleIt)
    |> take(5)
// resultado: List(4, 8, 12, 16, 20)
```

The pipe operator desugars `x |> f` into `f(x)` and `x |> f(args...)` into `f(args..., x)`, passing the piped value as the final argument. This allows chaining pure Prelude functions such as `filter`, `map`, `take`, `drop`, `foldLeft`, and `sum` into clear, readable pipelines.

---

### N-ary Tuples (`Tuple2` - `Tuple8`)

SSharp provides native literal syntax and type annotations for heterogeneous tuples from arity 2 up to 8, without needing nominal classes:

```scala
// Literal syntax and type annotations:
val persona: (String, Int, Boolean) = ("Alice", 25, true)

// Positional field access (_1, _2, _3):
println(persona._1) // "Alice"
println(persona._2) // 25
println(persona._3) // true

// Destructuring in functions and pattern matching:
def format(t: (String, Int)): String = t match {
    case (nombre, edad) => nombre + " tiene " + edad + " años"
}

val mensaje = format(("Bob", 30)) // "Bob tiene 30 años"
```

Tuples can also be constructed using generic factories `Tuple2(...)` through `Tuple8(...)` or types `Tuple2[A, B]` through `Tuple8[...]`. Under the hood, tuples are emitted as immutable C# records (`SSharpTuple2<...>` to `SSharpTuple8<...>`), providing automatic structural value equality, readable `ToString` formatting, and positional pattern deconstruction.

---

### For-Comprehensions

SSharp supports monadic for-comprehensions with generators (`x <- xs`) and guards (`if condition`). In line with SSharp's *Pure Functions & Data First* philosophy, comprehensions are desugared directly into pure calls to the Prelude free functions `flatMap`, `map`, and `filter`, rather than OO methods:

```scala
val pares = for {
    x <- List(1, 2, 3)
    y <- List(10, 20)
    if x + y > 15
} yield x + y
// pares: List(21, 22, 23)
```

The compiler transparently translates the above expression into nested free function applications:

```csharp
// Pure functional desugaring generated in C#:
flatMap((x) => map((y) => (x + y), filter((y) => ((x + y) > 15), List(10, 20))), List(1, 2, 3))
```

For-comprehensions also work seamlessly with `Option` and other monadic data structures:

```scala
val optA: Option[Int] = Some(10)
val optB: Option[Int] = Some(20)

val sumOpt = for {
    a <- optA
    b <- optB
} yield a + b
// sumOpt: Some(30)
```

---

### Type Aliases (`type`)

SSharp allows defining transparent type synonyms using the `type` keyword. Type aliases simplify complex higher-order function signatures, tuple shapes, and domain concepts. They support generic type parameterization and undergo complete type erasure during C# code generation:

```scala
// Parameterized function type aliases:
type Predicate[A] = A => Boolean
type Transform[A, B] = A => B

// Tuple and primitive aliases:
type Point = (Double, Double)
type Name = String

// Usage in functions and values:
def isEven: Predicate[Int] = (x: Int) => x % 2 == 0
def double: Transform[Int, Int] = (x: Int) => x * 2

def applyFilter[T](p: Predicate[T], xs: List[T]): List[T] = filter(p, xs)

val origin: Point = (0.0, 0.0)
val user: Name = "Alice"
```

Type aliases are resolved and expanded transparently by the `TypeChecker` and `CodeGenerator`, mapping directly to the underlying CLR functional types (`Func<...>`, tuples, primitives) without runtime overhead.

---

### Generic Variance

SSharp supports Scala-style variance annotations on type parameters. Use `+T` for **covariance** and `-T` for **contravariance**:

| Annotation | Variance | Meaning |
|---|---|---|
| `[+T]` | Covariant | If `B <: A`, then `F[B] <: F[A]` |
| `[-T]` | Contravariant | If `A <: B`, then `F[A] <: F[B]` |
| `[T]` | Invariant (default) | `F[T]` is only a subtype of itself |

```scala
// Covariant: Container[Cat] <: Container[Animal]
trait Container[+A]

// Contravariant: Printer[Animal] <: Printer[Cat]
trait Printer[-A]

// Invariant (default)
trait MutableBox[A]

// Combined — like Function1 in Scala
trait Function1[-A, +B]

// Case class fields are covariant-safe (immutable records),
// so +T can safely appear as a constructor parameter:
case class Box[+A](value: A)
```

The type checker enforces variance positions: using a `+T` param as a function parameter type is a compile-time error, and using a `-T` param as a field type is also rejected.

Traits with variant type parameters are emitted as C# **interfaces** with `out`/`in` modifiers, giving variance guarantees at both the SSharp type-checking level and the .NET runtime level:

```csharp
// SSharp:  trait Container[+A]
// C# output:
public interface Container<out A> {}

// SSharp:  trait Printer[-A]
// C# output:
public interface Printer<in A> {}
```

---

## Example: Full Program

```scala
import "SSharp.Runtime"

sealed trait Shape
case class Circle(radius: Double) extends Shape
case class Rectangle(width: Double, height: Double) extends Shape

def area(s: Shape): Double = s match {
    case Circle(r)       => 3.14159 * r * r
    case Rectangle(w, h) => w * h
}

def factorial(n: Int): Int =
    if (n <= 1) 1 else n * factorial(n - 1)

@tailrec
def len[T](l: List[T])(default : Int): Int = l match {
    case Nil => default
    case head::tail => len(tail, default + 1)
}

def lenDef[T](l: List[T]): Int = len(l, 0)

def sum(x: Int)(y: Int): Int = x + y

def main(): Unit = {
    val c = Circle(5.0)
    val r = Rectangle(4.0, 6.0)
    val l = List(1, 2, 3)
    val add2 = sum(2)

    println("Circle area: " + area(c))
    println("Rectangle area: " + area(r))
    println("5! = " + factorial(5))
    println("length of list [1, 2, 3] = " + len(l, 0))
    println("length of list [1, 2, 3] = " + lenDef(l))
    println("add 2 to 3= " + add2(3))
    val resultAdd2 = if (add2(10) == 12) "Yes" else "No" 
    println("add 2 to 10= " + resultAdd2) 
}
```

**Generated C# output:**

```csharp
using System;
using System.Collections.Generic;
using SSharp.Runtime;
using static SSharp.Runtime.Predef;

namespace SSharp.Generated;

public interface Shape {}
public record Circle(double radius) : Shape;
public record Rectangle(double width, double height) : Shape;

public static class Program
{
    public static Circle Circle(double radius) => new Circle(radius);
    public static Rectangle Rectangle(double width, double height) => new Rectangle(width, height);

    public static double area(Shape s) => (s) switch
    {
        Circle(var r) => ((3.14159d * r) * r),
        Rectangle(var w, var h) => (w * h),
        _ => throw new System.InvalidOperationException("Pattern match failed")
    };

    public static int factorial(int n) => ((n <= 1) ? 1 : (n * factorial((n - 1))));

    public static int len<T>(SSharp.Runtime.SSharpList<T> l, int @default)
    {
        while (true)
        {
            switch (l)
            {
                case SSharp.Runtime.Nil<T>:
                    {
                        return @default;
                    }
                case SSharp.Runtime.Cons<T>(var head, var tail):
                    {
                        SSharp.Runtime.SSharpList<T> _tailrec_temp_l_0 = tail;
                        int _tailrec_temp_default_1 = (@default + 1);
                        l = _tailrec_temp_l_0;
                        @default = _tailrec_temp_default_1;
                        continue;
                    }
                default:
                    throw new System.InvalidOperationException("Pattern match failed");
            }
        }
    }

    public static int lenDef<T>(SSharp.Runtime.SSharpList<T> l) => len(l, 0);

    public static int sum(int x, int y) => (x + y);

    public static SSharp.Runtime.Unit main()
    {
        var c = Circle(5d);
        var r = Rectangle(4d, 6d);
        var l = List(1, 2, 3);
        var add2 = new System.Func<int, int>((_p0) => sum(2, _p0));
        println(("Circle area: " + area(c)));
        println(("Rectangle area: " + area(r)));
        println(("5! = " + factorial(5)));
        println(("length of list [1, 2, 3] = " + len(l, 0)));
        println(("length of list [1, 2, 3] = " + lenDef(l)));
        println(("add 2 to 3= " + add2(3)));
        var resultAdd2 = ((add2(10) == 12) ? "Yes" : "No");
        return println(("add 2 to 10= " + resultAdd2));
    }

    public static void Main(string[] args)
    {
        main();
    }
}
```

---

## Type System

| SSharp Type   | C# Type                          |
|---------------|----------------------------------|
| `Int`         | `int`                            |
| `Double`      | `double`                         |
| `String`      | `string`                         |
| `Boolean`     | `bool`                           |
| `Unit`        | `SSharp.Runtime.Unit`            |
| `Any`         | `object`                         |
| `List[A]`     | `SSharp.Runtime.SSharpList<A>`   |
| `Option[A]`   | `SSharp.Runtime.SSharpOption<A>` |
| `(A, B)`      | `SSharp.Runtime.SSharpTuple2<A, B>` |
| `(A, B, C)`   | `SSharp.Runtime.SSharpTuple3<A, B, C>` |
| `(A1, ..., An)` (arities 2..8) | `SSharp.Runtime.SSharpTupleN<...>` |
| `(A) => B`    | `System.Func<A, B>`              |

---

## License

[MIT](LICENSE)
