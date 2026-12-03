# Transitional access

These APIs bridge existing static callers to the orchestrator while code moves to constructor injection:

- `Conf<T>` exposes validated settings to callers that cannot receive them through a constructor.
- `Service<T>` exposes initialized services to legacy callers.
- `LegacyIniCompatibility` reads the existing `steamengine.ini` format.
- `ProcessSettingsBootstrap` seeds static values that GMs can change at runtime (the NPC activity window and
  performance counters) from their settings.
- `AuxiliaryConsoleHost` adapts auxiliary console login and commands to static accounts, commands and host
  recovery controls. It preserves request order and takes the game lock outside the link's protocol workers.

New services should take settings and service dependencies through their constructors. When a legacy caller is
updated to do the same, remove its `Conf<T>` or `Service<T>` lookup. Remove the INI compatibility layer when
the configuration format is deliberately migrated, and the bootstrap when those values are owned by services. Do not add new static settings or service access paths.
Replace the console adapter's static calls with injected account and execution capabilities as those systems migrate.
