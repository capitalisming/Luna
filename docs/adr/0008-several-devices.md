# 0008 · Several devices

Accepted. 0.3.0 refused to work with two receivers and assumed one everywhere. Keep DeviceController, which was tried on hardware, and give every device its own instance behind a DeviceManager instead of teaching one controller about several sessions. Independent lanes need no shared lock.

Two units of one model can hold equal settings, so values never show which one a change was meant for. Every change names its connection, and a missing name is refused. The same check repeats in the host, the controller and, by container, on the opened handle.

Models are a static list. A plug-in system would load foreign code that talks to hardware, for no present need. Features are data reported by the session rather than an interface per feature, so that no feature can bypass the lane. Identity for settings is a digest of the Windows container. It may change with the USB port, which loses a name but never misdirects a command.
