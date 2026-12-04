# DavDisk 图标

本目录图形为本项目原创绘制，随项目按 MIT 许可提供，可用于商业软件。

- `DavDisk.svg`：可编辑矢量源文件，云朵与磁盘组合，蓝紫色方形底。
- `DavDisk.ico`：Windows 多尺寸图标，包含 16、20、24、32、40、48、64、128、256 像素。
- `DavDisk.png`：256 像素透明背景导出。
- `DavDisk-mounted.ico/png`：绿色托盘状态，表示实际已确认挂载。
- `DavDisk-unmounted.ico/png`：灰色托盘状态，表示未挂载或等待恢复。

构建时 `scripts/IconBuilder.cs` 直接读取 SVG 几何生成 PNG / ICO；EXE、窗口、托盘与界面品牌图使用同一套图形，托盘通过不同底色区分状态。每种状态均包含上述 9 个尺寸。未使用外部图标库、图库或字体图标作为品牌标识。
