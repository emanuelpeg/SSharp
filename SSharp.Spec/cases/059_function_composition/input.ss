def add1(x: Int): Int = x + 1
def doubleIt(x: Int): Int = x * 2
def square(x: Int): Int = x * x

def main(): Unit = {
    // 1. Function composition using compose combinator
    val f1 = compose(doubleIt, add1)
    println(f1(5))

    // 2. Function composition using Haskell-style dot operator (.)
    val f2 = doubleIt . add1
    println(f2(5))

    // 3. Multi-stage composition (h . g . f)
    val f3 = square . doubleIt . add1
    println(f3(3))

    // 4. Composition combined with pipe operator (|>)
    val res1 = 5 |> (doubleIt . add1)
    println(res1)

    val res2 = 3 |> (square . doubleIt . add1)
    println(res2)

    // 5. Composing with lambda expressions
    val f4 = ((x: Int) => x + 10) . doubleIt
    println(f4(4))
}
