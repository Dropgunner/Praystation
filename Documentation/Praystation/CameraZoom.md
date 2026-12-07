# Station camera zoom

- **Laptop:** press `=` to zoom in, `-` to zoom out, or `Ctrl+0` to reset. The original numpad bindings (6, 4, 5) still work. Change any of these in **Options → Keybinds → Camera**.
- **Trackpad or mouse:** hold **Option** on Mac (Alt elsewhere) and scroll over the station. Regular scrolling is unchanged. The shortcut doesn't redirect scrolling over chat, menus, or maps, and doesn't take over a remote camera.

Living characters can zoom a little wider than the normal view. The camera reuses the server-checked zoom range and does not change fog of war, lighting, interaction distances, or the area the server sends to the client.

The headless `PlayerCameraZoomTest` verifies the default bindings, the server and client zoom targets, the cap, and reset for a standard humanoid.
