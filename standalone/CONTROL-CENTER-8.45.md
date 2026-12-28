# Full Control Center — 6.1.8.45

- Original desktop shell with a violet-tinted header, wider navigation, dark native title bar where supported, and a pinned save area.
- Full window opens centered within the island's monitor work area, adapts to DPI/available space and remains resizable/maximizable.
- Cards use two columns when the content area is at least 710 DIPs wide, then fall back to a single column. Complex cards span the full width. Longer pages remain scrollable rather than hiding controls.
- Compact Island settings retain their original layout. The actual settings controls, bindings, permissions and saved values are reused, not copied. The Owner Center keeps its embedded authentication and automatic fit behavior.
- The Windows workflow runs an independent WPF layout test at wide and narrow sizes before signing/publishing the beta executable. This test does not require or bypass an owner license. An actual owner-session/device UI check should follow installation.
