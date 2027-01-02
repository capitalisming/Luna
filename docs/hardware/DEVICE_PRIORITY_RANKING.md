# Device priority ranking

Which product to add after GM01 Pro. This is an engineering order based on public facts from 2027-01-02, not market data.

## Method

Each criterion gets 0 to 3 points. The weights are a judgement and can be changed.

| Criterion | Weight | 3 points | 0 points |
| --- | ---: | --- | --- |
| Protocol evidence | 3 | Several sources with hardware tests | None |
| Windows path without a new driver | 3 | Shown on Windows | Needs a replaced driver |
| Reuse of Luna's transport and codec | 2 | Same family as GM01 Pro | Nothing |
| Low hardware risk | 2 | Edits are volatile or reversible | Restart or flash write on each commit, or unknown |
| Use for Luna's purpose | 1 | EQ with several bands | No EQ |

The maximum is 33. Popularity is not scored, because no usable data was found. Prices were not checked.

| Rank | Product | Protocol | Windows | Reuse | Risk | Use | Score | Difficulty | Needs a unit | Recommendation |
| ---: | --- | ---: | ---: | ---: | ---: | ---: | ---: | --- | --- | --- |
| 1 | Dawn Pro 2 | 3 | 3 | 2 | 2 | 3 | 29 | Medium | Before any write | First USB DAC |
| 2 | Gaming Maestro | 2 | 2 | 3 | 2 | 3 | 25 | Low | One report, then a read trial | Easiest next step |
| 3 | CHU II DSP | 3 | 3 | 1 | 1 | 3 | 25 | Medium | Before any write | First in-ear |
| 4 | Space Travel 2 | 3 | 3 | 0 | 2 | 3 | 25 | High, new transport | Yes | First Bluetooth product |
| 5 | Moonriver 3 | 2 | 2 | 2 | 2 | 3 | 23 | Low after Dawn Pro 2 | One report, then a read trial | After Dawn Pro 2 |
| 6 | EDGE | 2 | 1 | 0 | 2 | 3 | 16 | Medium after Space Travel 2 | Yes | Later |
| 7 | MAY | 2 | 1 | 1 | 1 | 3 | 16 | High | Yes | Later |
| 8 | Space Travel | 2 | 1 | 0 | 2 | 2 | 15 | Medium after Space Travel 2 | Yes | Later, presets first |
| 9 | Golden Ages | 1 | 1 | 0 | 2 | 3 | 13 | Medium after Space Travel 2 | Yes | Later |
| 10 | Dawn Pro | 3 | 0 | 0 | 2 | 0 | 13 | High | Yes | Postpone |
| 11 | Ultrasonic | 0 | 1 | 0 | 2 | 3 | 10 | Unknown | Yes | Postpone |
| 12 | Moonriver 2 Ti | 2 | 0 | 0 | 2 | 0 | 10 | High | Yes | Postpone |

## Three groups

1. **Can move forward now, from public sources and offline tests:** Gaming Maestro, Dawn Pro 2, CHU II DSP, Moonriver 3. Parsers and codecs only. No support is announced.
2. **One Device Inspector report or a small read-only trial would settle the main question:** Gaming Maestro (report layout), CHU II DSP (Windows access), Moonriver 3 (report layout).
3. **Need a unit for real work:** Space Travel 2, EDGE, Golden Ages, Space Travel, Ultrasonic, MAY, Dawn Pro, Moonriver 2 Ti.

Products in groups 1 and 2 still need a unit before Luna writes to them.

## Plan for 0.5.0

| Product | Known | Missing | Smallest next step | Luna needs |
| --- | --- | --- | --- | --- |
| Gaming Maestro | ID, ten bands, slot 99, link check | Report layout, firmware versions, every reply | A report from an owner, then link and firmware reads with consent | Model table instead of fixed `35D8:0133` checks |
| Dawn Pro 2 | ID, layout, eight bands, save, hardware runs by others | Which slot plays, behaviour on Luna's path | Offline codec tests, then reads on a unit | Coefficients at 96 kHz, apply step, slots, save as an explicit action |
| CHU II DSP | ID, layout, commands, ranges, restart on commit | Windows layout on other units | A report from an owner | KT Micro codec, expected disconnect after a commit, warning about flash writes |
| Space Travel 2 | Battery, noise control, EQ on Windows by another project | Independent confirmation | A unit | Serial Bluetooth transport, identity without an address, capability query |

- **Most promising over USB:** Dawn Pro 2.
- **Most promising over Bluetooth:** Space Travel 2.
- **Easiest:** Gaming Maestro. It reuses the most code, but has less evidence than its score suggests: nobody has published a hardware test.
- **Most wanted by the community:** not determined. No comparable data was found. Requests through the device issue form can answer it.
- **Postpone:** Dawn Pro and Moonriver 2 Ti until there is a path without replacing drivers, and Ultrasonic until someone documents a unit.

Contracts that will need to grow: band count and filter types per model, meaning of Q for shelves, design sample rate, optional preamp, commit with an expected restart, slots, and two battery values.

No purchase is required for 0.4.0. Reports are voluntary, and owners are never asked to send commands.
