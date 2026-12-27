# Glossary

**ReceiverStatus** — The single authoritative description of what the receiver is doing
and what the user should see or do next. It owns the state decision, user-facing copy,
primary action, alerts, output warning, tray summary, and status accessibility text.
Callers consume this result rather than interpreting engine facts themselves.

**ReceiverState** — One of the fixed lifecycle positions a receiver can be in
(scanning, no device, idle, starting, connecting, connected/preparing, waiting for audio,
receiving, reconnecting, error, stopped, stopping). The state drives display styling and
is not inferred from localized status text.

**ReceiverFailure** — A typed reason the receiver could not be scanned, started, or kept
running. It carries a kind plus raw diagnostic detail; the kind is what user-facing copy
is derived from, while the raw detail stays available in diagnostics and logs.

**Phone source** — The bonded iPhone selected as the source of media audio. A phone source
can exist while the receiver is idle, connecting, or receiving.

**Output warning** — A non-error alert about the computer's current default playback
device, such as a missing device, muted output, or volume near zero. The output warning
is separate from receiver failures.
