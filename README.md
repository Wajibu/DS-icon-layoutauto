# 桌面图标布局工具

备份、恢复 Windows 桌面图标位置的小工具，附带一个一键重启资源管理器（explorer.exe）的程序。

## 功能

- **保存布局**：记录当前桌面所有图标的名字和位置。
- **恢复布局**：图标被打乱后，按名称匹配并恢复到保存时的位置。
- **原有图标优先**：新增的图标不会挤走原图标；恢复时先把原图标放回原位，再把新增图标放到最近的空位（遇到互相占位会借助临时空格轮换）。
- **查看布局**：查看已保存的图标列表。
- **修复白图标**：桌面图标变成白色空白页时，重建图标缓存并重启资源管理器。
- **自动备份**：每次重新保存前，旧的布局自动留一份到 `layouts\history\`。
- **错误保护**：分辨率/缩放比例不一致时中止，避免图标错位；自动排列开启时拒绝恢复，避免无效操作。
- **一键重启资源管理器**：双击 `一键重启资源管理器.exe` 即可，桌面会闪一下。

## 下载与运行

可以在 [Releases](https://github.com/Wajibu/DS-icon-layoutauto/releases/latest) 下载编译好的 exe；仓库根目录也包含同样编译好的程序：

| 文件 | 作用 |
| --- | --- |
| `桌面图标布局.exe` | 主程序，双击打开菜单：1 保存 / 2 恢复 / 3 查看 / 4 修复白图标 / 0 退出 |
| `一键重启资源管理器.exe` | 重启 explorer.exe |

首次运行未签名的 exe 时，Windows SmartScreen 可能提示“Windows 已保护你的电脑”，点“更多信息 → 仍要运行”即可（源码完全公开，可自行检查、编译）。

如果 exe 是从浏览器下载的，建议先右键 exe → 属性 → 勾选“解除锁定”。

### 创建桌面快捷方式

右键 `桌面图标布局.exe` → 创建快捷方式，然后把快捷方式放到桌面，并在“属性 → 目标”后面加上参数：

- 保存：`"…\桌面图标布局.exe" save`
- 恢复：`"…\桌面图标布局.exe" restore`
- 修复白图标：`"…\桌面图标布局.exe" repair`

加 `--no-pause`（如 `save --no-pause`）可以让窗口执行完不等待回车。

## 使用方法

1. **先摆好桌面**：把桌面图标按自己想要的样子摆好。
2. 打开 `桌面图标布局.exe`，选 `1`（或运行 `桌面图标布局.exe save`），看到“已保存 N 个桌面图标”。
3. 以后图标被打乱时，打开菜单选 `2`（或运行 `桌面图标布局.exe restore`），图标会按名字匹配并回到保存的位置。
4. 如果图标无法拖到右下角、布局异常，双击 `一键重启资源管理器.exe`。
5. 如果桌面图标变成白色空白页，打开 `桌面图标布局.exe` 选 `4`（或双击 `修复桌面图标显示.lnk`，或运行 `桌面图标布局.exe repair`），程序会重启资源管理器并删除 `%LOCALAPPDATA%\Microsoft\Windows\Explorer\iconcache*.db`，让系统重建图标缓存。

保存的布局在程序同目录的 `layouts\layout.txt`，是可读的文本格式。

### 命令行

```text
桌面图标布局.exe save              保存当前布局
桌面图标布局.exe restore           恢复已保存布局
桌面图标布局.exe list              查看已保存布局
桌面图标布局.exe repair            修复白图标（重建图标缓存）
桌面图标布局.exe restore --scale   分辨率/缩放不一致时按比例近似恢复
```

所有命令都可以加 `--no-pause`。

## 注意事项

- 桌面“右键 → 查看 → **自动排列图标**”必须关闭，本工具才能自由摆放图标；建议开启“将图标与网格对齐”。
- 恢复默认要求当前分辨率 + 缩放比例与保存时一致，不一致会提示并中止；确认要按比例近似恢复时可加 `--scale`。
- 按图标**名称**匹配，图标被删除或改名后不会被恢复（会列出找不到的图标）；同名图标按先后顺序依次匹配。
- 保存布局之后**新增**的桌面图标不参与原位恢复，会被移动到距离当前位置最近的空余网格，不会抢占原图标的位置；如果桌面已满，会在输出中提示无法移动的新增图标。
- 桌面实际显示的是“用户桌面 + `C:\Users\Public\Desktop`（公共桌面）+ 系统图标”，保存/恢复会覆盖这三类图标。
- 仅支持 Windows 10/11 64 位 + 系统默认资源管理器桌面。
- 请用普通用户身份直接双击运行；**不要**从受限沙箱或聊天窗口里“打开”，否则会出现“无法访问资源管理器进程（错误码 5）”。遇到该错误时先尝试直接双击，仍失败可右键“以管理员身份运行”，并把程序同目录 `layouts\last_error.txt` 的内容用于排查。
- 不需要管理员权限，不修改注册表。

## 构建

需要 Windows 自带的 .NET Framework 4.x 编译器（`csc.exe`，C# 5 语法）。

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

默认输出到 `_build\桌面图标布局.exe` 和 `_build\一键重启资源管理器.exe`；`-OutputDir .` 可直接输出到仓库根目录替换现有 exe：

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1 -OutputDir .
```

## 源码结构

| 文件 | 说明 |
| --- | --- |
| `src\IconLayout.cs` | 主程序：枚举桌面图标、读写位置、保存/恢复布局、修复白图标（重建图标缓存）、菜单和命令行 |
| `src\Diagnostics.cs` | 无法打开资源管理器进程时收集完整性级别、会话、进程等诊断信息 |
| `src\RestartExplorer.cs` | 一键重启 explorer.exe（WinForms，错误用弹窗提示） |
| `build.ps1` | 使用系统 csc 编译上述程序 |

## 工作原理（简述）

桌面图标位于资源管理器（explorer.exe）的 `SysListView32` 列表控件中。程序通过 `Progman / SHELLDLL_DefView / SysListView32`（找不到时枚举顶层窗口）定位该控件，再跨进程发送 ListView 消息：

- `LVM_GETITEMTEXTW` 读取图标名称
- `LVM_GETITEMPOSITION` 读取图标位置
- `LVM_SETITEMPOSITION` 设置图标位置

修复白图标时会结束 `explorer.exe`，删除 `%LOCALAPPDATA%\Microsoft\Windows\Explorer\iconcache*.db` 和旧的 `%LOCALAPPDATA%\IconCache.db`，然后重新启动资源管理器并调用 `ie4uinit.exe -show` 刷新图标。不修改系统文件或注册表。

## 许可

[MIT](LICENSE)
