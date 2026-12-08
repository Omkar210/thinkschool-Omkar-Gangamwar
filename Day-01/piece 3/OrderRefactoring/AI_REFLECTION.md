# AI_REFLECTION — Claude Code vs GitHub Copilot

> **DRAFT.** The Claude Code sections describe what happened in my session. Every `[FILL IN]` must
> come from my own Copilot session. Rewrite everything in my own words and delete this note.
> Target: 200–300 words.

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

[FILL IN: which tests it wrote from my comments, roughly how much typing it saved, which patterns it copied from `OrderServiceTests`.]

## Where Copilot suggested something subtly wrong

[FILL IN: a real example. Things I checked: the field name (`items[0].quantity`, lowercase), whether
it tested the rule or the service, whether it used a library we don't have (Moq, FluentAssertions),
whether the assertion would pass for the wrong reason.]

## 2 AM prod incident: which one first?

[FILL IN with my own answer and one reason.]
