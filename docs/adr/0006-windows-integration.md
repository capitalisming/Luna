# 0006 · Shell integration

Accepted. Keep the WPF window alive for system broadcasts and restoration. Use BCL NotifyIcon with a native menu instead of a tray package or custom Shell_NotifyIcon marshalling. Handle TaskbarCreated and explicit exit. Hidden UI keeps memory resident but avoids polling. Per-session activation does not provide cross-session HID exclusivity.
