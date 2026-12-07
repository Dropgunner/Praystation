# Station camera zoom

- **Keyboard:** on a US layout, press `+` (Shift+=) or `=` to zoom in and `-` to zoom out. Numpad `+` and `-` also work, regardless of layout. Use `Ctrl+0` to reset. The original numpad bindings (6, 4, 5) still work. To bind the keys labeled `+` and `-` on a different layout, use **Options → Keybinds → Camera**.
- **Trackpad or mouse:** scroll up or down over the station. No modifier key is needed. The shortcut doesn't redirect scrolling over chat, menus, or maps, and doesn't take over a remote camera.

Living characters can zoom a little wider than the normal view. The camera reuses the server-checked zoom range and does not change fog of war, lighting, interaction distances, or the area the server sends to the client.

The headless `PlayerCameraZoomTest` verifies the default bindings, the server and client zoom targets, the cap, and reset for a standard humanoid.
