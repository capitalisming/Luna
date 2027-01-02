# Delivery record

| Phase | Prerequisite | Exit check | Status |
| --- | --- | --- | --- |
| 0 Research | Local inventory | Choose stack and identify constraints | Done, WPF chosen offline |
| 1 Foundation | Stack | Shared contracts, ownership, dependency graph, simulator and successful base build | Passed on 2026-12-31 with six projects and simulator readback before parallel implementation |
| 2 Parallel work | Foundation | Windows shell, visual UI, passive discovery | Integrated, UI harness added as project seven |
| 3 Integration | Typed state | Physical inventory and simulator independently verified | Live desktop client passed a first physical trial, see HARDWARE_SAFETY |
| 4 Reliability | Integrated app | Real sleep, hot plug, Explorer restart, monitor and soak tests | Partial, see TESTING |
| 5 Performance | Release build | Repeatable baseline, budgets and controlled follow-up | Short runs only, see PERFORMANCE |
| 6 Publication | Reliability and owner decisions | Reproducible portable build, CI, license, release review and signing strategy | Public since 0.3.0, unsigned. 0.4.0 adds sessions for several devices |

Planned for 0.4.1: comparing two curves, a preview of imported files, system volume and hot keys. Support for a second kind of GM01 Pro
receiver needs an owner of one. No dates are promised. See [integration review](GM01_INTEGRATION.md) for the desktop boundary, cancellation and rollback requirements.
