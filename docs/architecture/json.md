# JSON

How ProLang programs write and read JSON, why it is done this way, and how fast it is. The API is in [`std/json/convert.prl`](../../std/json/convert.prl); [examples/41-json](../../examples/41-json/json.prl) shows it in use.

```prolang
import "json/convert"

class Person
{
    @[json::Required] id: int;
    name: string;
    @[json::Name("e-mail")] email: string;
    @[json::Ignore] password: string;
    tags: List<string>;
}

let text: string = json::text(person)                        // {"id":7,"name":"Ada","e-mail":"","tags":["new"]}
let read: json::Result<Person> = json::read<Person>(text)      // read.ok, read.value, read.error
let wrong: string = json::read_into("{\"name\":\"Grace\"}", person)      // only what the text has changes
```

## Layers

| Module | What it does |
| --- | --- |
| `json/convert` | whole values of any type, with code the compiler writes from their fields |
| `json/reader`, `json/writer` | JSON piece by piece, for a type's own `to_json` and `from_json` and for JSON that follows no class |
| `text/float`, `text/digits`, `text/base64` | numbers and bytes as text |

The older `json` module (`json::parse`, a tree of nodes) stays as it is; manifests are read with it.

## No reflection, no generator

There is nothing in the language for JSON. `json/convert` is ordinary generic code that asks the compiler about its type parameter and goes through its fields ([book, 5.2](../book/05-functions-methods-generics-and-ffi.md)). What is left in the program for a class is what one would write by hand: a call for each field, with the name and the comma as one constant text. A type that has no JSON, such as a pointer, is an error of the compiler, which says where it was found.

## Rules

- **Types.** Whole numbers have to fit into the type of the field. `f32` and `f64` get the shortest text that gives the same number again; NaN and infinity become `null`. `[uint8]` is base64 text. `HashMap<string, T>` is an object with its members in no particular order. Classes, structs, `List<T>`, slices and arrays do as one expects.
- **Missing and null.** A member that is missing leaves its field alone, and so does `null` in a field that cannot be null. Unknown members are checked and skipped. `@[json::Required]` asks for a member that is there and not null.
- **Lists and maps are never null** after reading, and one that was never set is written as `[]` or `{}`. Text that was never set is `""`.
- **Strict.** RFC 8259 and nothing more, valid UTF-8 only, no member twice in a class or map, no more than 64 objects and lists in each other in either direction. The last also ends the writing of a value that contains itself.
- **Errors are values.** The first mistake is kept with its position. Its place is only worked out for the message, by reading once more up to it: `items[2].price: expected a number, got text (line 3, column 14)`. Names from the text are cut and escaped in it.

## Speed

- Text goes eight bytes at a time in both directions; a word is checked for quotes, backslashes, control characters and bytes beyond ASCII at once.
- A reader first compares with the `"name":` of the field that comes next. Without spaces and in the order of the fields, as programs write it, that single comparison replaces reading and looking up the name. Any other order works as well and costs a comparison with each field.
- Every value is written with a comma behind it, which the end of an object turns into its bracket.
- Numbers of few decimals are written directly; the others with the Schubfach method and read with that of Eisel and Lemire, both exact.

Measured against `System.Text.Json` of .NET 11 (Release) on an Intel i5-10210U under Windows 11: the same objects of seven members, one of them a list of three texts and one an object, both programs giving the same 178 and 18,977 bytes. Each figure is the best of four rounds in which the programs took turns, each round being the best of five.

| | ProLang | .NET, generated code | .NET, reflection |
| --- | --- | --- | --- |
| write 1 object | 0.52 µs | 0.52 µs | 0.81 µs |
| write 100 objects | 57 µs | 61 µs | 88 µs |
| read 1 object | 1.17 µs | 1.54 µs | 1.40 µs |
| read 100 objects | 116 µs | 140 µs | 157 µs |

Single rounds differed by up to a fifth, so writing is to be taken as equal.

## Tests

`tests/json` has the rules above. Beyond that, reading and writing were compared with Python's `json` on random data: texts, damaged texts, and objects with members missing, repeated, unknown and out of order.
