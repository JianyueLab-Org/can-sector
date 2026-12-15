# 地图菜单与窗口（CAN 插件）

- **地图菜单分级**：主窗口、第二 ASD 和地面窗口的地图菜单按机场和类别分级。`ZBAA PROC` 并入 `ZBAA`；`类别 · 名称` 的图层按类别分级（SID 离场、STAR 进场、IAP 进近、CONV 传统、RNAV），如 `SID RNAV · BOTP2G 18R` 在 离场 → RNAV 下显示为 `BOTP2G 18R`；`XXX 边界` 收进“席位边界”。只有一项的类别不另开子菜单。只移动客户端自己的菜单项，开关和默认图层不变。
- **地面图旋转**：地面窗口菜单栏多一项“旋转”：北朝上、顺 / 逆时针 15° 和 90°，或某条跑道方向朝上。按机场存在客户端数据目录 `SectorTheme\ground-rotation.txt`。
- **恢复上次窗口**：记下从窗口菜单打开的子窗口、位置、大小和（第二 ASD / 地面窗口的）席位，下次载入同一配置包后重新打开。每个配置包一份 `SectorTheme\windows-<配置包>.txt`。设置 → 恢复上次窗口 可以关闭。

客户端钩子：`AsdView.ExtraRotation`、`AsdView.PositionLoaded`、`MainWindow.ChildWindowName`。
