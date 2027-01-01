# 0002 · Composition

Accepted. Separate device and UI ownership requires a stable boundary. A monolithic window would mix protocol and rendering, while a DI container adds runtime dependencies here. Use a composition root, plain constructors, one core and two backend assemblies. Windows integration and presentation share App. Enforce their internal boundary through ownership and review.
