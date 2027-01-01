# 0004 · Session lifetime

Accepted. Removal can overtake a command. Replace polling and an unbounded queue with notification-triggered refresh, a serial lane, request cancellation and current-ticket publication. Reject competing writes. A native operation that ignores cancellation delays its successor, so backends must bound each call.
