# AI_REFLECTION — Claude Code vs GitHub Copilot

## What Claude got right

I asked Claude Code to move the five request checks out of `OrderService.ValidateRequest` into
strategy classes behind `IOrderValidationRule`. It didn't over-engineer: no validation library, no
reflection scanning, and the stock and pricing checks stayed in the service because they need the
database. It kept the four per-line checks in one rule, because splitting them would change which
error a client sees first. Before changing anything it recorded 15 validation responses, then
replayed them afterwards: identical.

## Where I would have caught a bug it introduced

The file-split script it wrote crashed halfway, after it had already deleted the combined file, so
two rules existed nowhere on disk. It noticed from the `ls` output and rewrote them, but if I only
read the final message I would have missed it. In the previous piece it also turned malformed JSON
from 400 into 500 by adding `UseExceptionHandler()`. Replaying real requests caught that, not the tests.

## What Copilot saved me

From three one-line comments, Copilot generated about 65 lines: three complete tests plus a helper that runs the rules in order. It picked up the request setup and the lowercase items[0].quantity field name from the existing code, so I mostly reviewed instead of typing.

## Where Copilot suggested something subtly wrong

The tests only assert the error field, not the message. The negative-quantity test expects items[0].quantity, but the "cannot exceed 999" error uses the same field, so the test can't tell the two apart. Its helper also copies the service's validation loop, so the tests check their own copy instead of OrderService.

## 2 AM prod incident: which one first?

Claude Code. In an incident I need to read logs, search several files and run commands, and Copilot only works inside the file I have open.