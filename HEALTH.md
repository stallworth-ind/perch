Run a one-time check of all current BlueStacks players:

```powershell
python bluestacks_health.py
```

Monitor every 10 seconds (Ctrl+C stops):

```powershell
python bluestacks_health.py --watch 10
```

Check that specific players are running, using the same config and aliases as the launcher:

```powershell
python bluestacks_health.py --instance "joose,bayou"
python bluestacks_health.py --group 1
python bluestacks_health.py --memory-mb 4096
```

The helper reports PID, CPU use, working-set memory, window responsiveness, and
the player window title. High-memory warnings also name the affected player and
PID beneath the table. If an instance ID is unavailable, use its window title
to locate it or match its PID in Task Manager's Details tab.
CPU is sampled for one second; 100% represents one fully used logical core.
The default 3,072 MB warning is a host working-set threshold, not the Android RAM
allocation: a player may legitimately use more host memory than its guest RAM.
Window responsiveness does not confirm Android or game readiness. A player
without a main window is reported as unknown rather than healthy.

If Windows hides command lines, instance names are unknown and selected-instance
checks cannot establish whether those players match. Try running the helper from
an administrator terminal. Unknown players remain visible even with a filter.

The helper never stops, restarts, or changes players. Exit codes: 0 = no warnings,
1 = health warnings, 2 = inspection/configuration failure, 130 = interrupted.
In watch mode, the interval is a delay after each check; each check also takes
about one second to sample CPU use.
