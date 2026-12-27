# Temperature monitoring dependency

Eclipse uses the unmodified NuGet package LibreHardwareMonitorLib 0.9.6
(https://www.nuget.org/packages/LibreHardwareMonitorLib/0.9.6), licensed under
the Mozilla Public License 2.0. Corresponding source, license and bundled
module notices are available at https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/tree/v0.9.6
and https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/blob/v0.9.6/LICENSE.

Some CPU sensors require a separately installed official signed PawnIO kernel
driver. The user may choose the official edition from https://pawnio.eu/.
Eclipse does not redistribute, automatically install or change the configuration
of the PawnIO driver. It uses the upstream sensor APIs only for readings; no
fan, voltage, clock, or other hardware control features are exposed.
