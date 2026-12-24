# Time and logging

Dates, lengths of time, stopwatches, timers and logs: how they are used, and what was decided about them. Windows x86-64 only. The code is in [`std/time`](../../std/time/datetime.prl) and [`std/log`](../../std/log.prl); [examples/45-logging-and-time](../../examples/45-logging-and-time/logging_and_time.prl) shows all of it in use.

```prolang
import "time"
import "log"

let started: time::DateTime = time::now()
let watch: time::Stopwatch = time::Stopwatch->started()
...
log::with("rows", rows)->with("took", watch->elapsed())->info("import finished")
// 2026-12-23 14:03:40.123 INFO  import finished rows=1200 took=81.4326ms
```

## Modules

| Module | What it does |
| --- | --- |
| [`time/duration`](../../std/time/duration.prl) | `time::Duration`: a length of time as a value |
| [`time/datetime`](../../std/time/datetime.prl) | `time::DateTime`: a moment, the calendar, texts, local time |
| [`time/stopwatch`](../../std/time/stopwatch.prl) | `time::Stopwatch` and `time::clock`, on a clock that never goes back |
| [`time/timer`](../../std/time/timer.prl) | `time::Timer`, `time::every`, `time::after`, `time::sleep`, on the scheduler of `async` |
| [`log`](../../std/log.prl) | loggers, levels, fields |
| [`log/record`](../../std/log/record.prl) | a record, as a line of text and as JSON |
| [`log/output`](../../std/log/output.prl) | the console, files, rolling and daily files, functions |

`import "time"` brings all four modules of `time`. Everything that is imported becomes part of the program, so one that only needs dates is smaller with `import "time/datetime"`.

## Dates and times

A `DateTime` is a struct of a moment in units of 100 ns, and of how many minutes the clock that shows it is ahead of UTC. Comparing looks at the moment only. It holds the years 1 to 9999.

**Local time keeps to the rules of the zone.** `time::now`, `time::local` and `to_local` make times that follow the time zone the computer is set to, in calculations too. Calendar steps go by the clock on the wall, `add` and `add_hours` by the time that passes:

```prolang
let noon: time::DateTime = time::local(2026, 3, 28, 12, 0, 0)       // in Berlin, the day before summer time
noon->add_days(1)       // 2026-03-29T12:00:00+02:00, 23 hours later
noon->add_hours(24)     // 2026-03-29T13:00:00+02:00
```

A clock reading there is twice, when the clocks are set back, is the first of the two. One that is left out, when they are set forward, is as much later as the clocks are. The rules come from Windows, which knows those of past years as well.

**Months can be shorter.** A month after 31 January is the last day of February, and a year after 29 February is 28 February.

**What does not fit stays at the end.** Calculations that leave the years 1 to 9999 stop at the first or the last moment, and a `Duration` at the longest there is. There are no exceptions in the language, and a server must not stop because a client asked for a date in a million days. `time::utc(2026, 2, 30, …)` in contrast is a mistake in the program and stops it; `time::is_date` tells beforehand.

**Texts.** `to_string` writes ISO 8601 as RFC 3339 has it, `parse` reads that and its common variations; a time without an offset is taken for UTC, and `as_local` makes a local time of it. `format` and `parse_format` go by patterns such as `dd.MM.yyyy HH:mm`, with the letters .NET has. Names of months and days are English. Reading answers a `time::Result`, whose `ok` is false for whatever is not a date.

**JSON.** In a class that is written with [`json/convert`](json.md) a `DateTime` is its ISO 8601 text and a `Duration` a text such as `1h30m`; OpenAPI descriptions say `date-time`. The two know nothing of the JSON modules, so programs without JSON do not carry them.

There are no time zones by name other than the one of the computer, and no leap seconds.

## Stopwatches and timers

`time::clock` and `time::Stopwatch` use the performance counter, which does not follow changes to the date and time of the computer.

Timers belong to the tasks of an async program, which take turns on one thread. While a timer waits, others run; one that is due waits until the running task awaits something. How exactly a timer is on time depends on how long Windows sleeps, which can be some milliseconds longer than asked for.

- `while (await timer->tick()) { … }` runs once for each beat, until `timer->stop()`, which also ends a wait that is going on.
- `time::every(interval, state, work)` and `time::after(delay, state, work)` call `work(state)`. Functions capture nothing in ProLang, so what they need is handed over with `state`.
- Beats keep to the times they were planned for: a late one does not delay those that follow. Beats that were missed altogether count as one.

## Logging

Without any setup, records from the level `INFO` on go to the console, in colours when it is an interactive terminal (Windows Console, Windows Terminal, ConPTY, or Mintty/Git Bash) or when `FORCE_COLOR` / `CLICOLOR_FORCE` is set, and plain when redirected or when `NO_COLOR` is set. Use `log::set_color(bool)` or `log::Output->console()->colored()` / `->no_color()` to override. The levels are `TRACE`, `DEBUG`, `INFO`, `WARN`, `ERROR` and `CRITICAL`; `OFF` is for none.

```prolang
log::set_level(log::level_of(args[0]))                          // "debug", as an option of the program
log::add_output(log::Output->daily_file("logs/app.log", 14)->as_json())
log::add_output(log::Output->rolling_file("errors.log", 10485760, 5)->at_least(log::Level.ERROR))

let db: log::Logger = log::named("db")                          // the same one wherever it is asked for
db->set_level(log::Level.DEBUG)                                 // and its own level
db->with("table", "orders")->with("rows", 12)->warn("a slow query")
```

| Text | JSON |
| --- | --- |
| `2026-12-23 14:03:40.123 WARN  [db] a slow query table=orders rows=12` | `{"time":"2026-12-23T14:03:40.123+03:00","level":"WARN","logger":"db","message":"a slow query","table":"orders","rows":12}` |

**Fields rather than text.** What varies belongs into fields, where a machine finds it again. `with` answers a new logger, so that one for a request or a job can be made once and passed around. Values can be text, numbers, `bool` and whatever has a `to_string`; anything else is an error of the compiler.

**Nothing in a record can pass for another record.** Logs are full of what strangers have sent. In the text form further lines of a message are indented and control characters are written as `\u001b`, so that no one can add a line of their own or send commands to a terminal. The JSON form is always one line.

**Nothing is held back.** Each record is written before the call returns, in one piece and with one call to the system, so what a program has logged is there when it stops for whatever reason. That is done on the thread of the program, like all of it.

**Files are shared.** Several processes can write to the same file, as the [workers of a web server](networking.md) do: Windows adds each piece at the end. That goes for rolling files too: whoever finds the file full locks it and renames it, and the others notice that theirs is not the current one any more. A file someone else has moved or removed is replaced within a second.

**A log does not stop the program.** If a file cannot be written, that is said once on the error stream, and tried again every second. `Output.error` has the reason.

A web application writes each request to the logger `web` once it is told to with `app->use_logging()`; see [web.md](web.md#logging).
