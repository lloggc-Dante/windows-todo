# 轻待办

轻待办是一款单机、离线的 Windows 待办事项应用，提供主窗口与桌面贴片。任务和设置保存在本机，无需注册账号即可使用。

## 功能

- 管理多个清单，创建、编辑、删除、排序和完成任务。
- 记录任务备注、截止日期与时间，支持重复任务。
- 按设置提前提醒，并发送 Windows 系统通知。
- 通过桌面贴片查看和操作任务，支持调整尺寸与任务顺序。
- 支持系统托盘、关闭窗口时隐藏到托盘，以及登录 Windows 后自动启动。
- 手动导出和导入 JSON 备份，备份包含清单、任务、完成历史和设置。

## 技术架构

- **Electron 45**：承载桌面主进程、窗口、托盘、提醒和系统集成。
- **Vue 3 + TypeScript**：构建主窗口与桌面贴片的用户界面。
- **better-sqlite3**：通过本地 SQLite 数据库持久化任务、清单和设置。
- **.NET Framework 4.8 WPF**：实现原生 Windows 桌面贴片；C# 源码位于 `native-widget/`，由构建脚本编译为 x64 可执行文件。

## 环境要求

- Windows x64。
- Node.js 22 及随附的 npm。
- .NET Framework 4.8，用于编译和运行 WPF 桌面贴片。

## 安装依赖

克隆仓库后，在项目根目录执行：

```powershell
npm ci
```

## 开发

启动 Electron 与 Vite 开发环境：

```powershell
npm run dev
```

首次运行端到端测试或执行完整构建前，也可以单独编译原生桌面贴片：

```powershell
npm run build:native-widget
```

生成文件为 `native-widget/bin/LightTodo.Widget.exe`。

## 测试

执行 TypeScript 类型检查：

```powershell
npm run typecheck
```

执行单元测试：

```powershell
npm test
```

编译原生桌面贴片并运行其自检：

```powershell
npm run build:native-widget
$widget = Resolve-Path '.\native-widget\bin\LightTodo.Widget.exe'
$process = Start-Process -FilePath $widget -ArgumentList '--self-test' -Wait -PassThru
if ($process.ExitCode -ne 0) { throw "原生组件自检失败，退出码：$($process.ExitCode)" }
```

执行 Playwright 端到端测试：

```powershell
npm run test:e2e
```

端到端测试的全局设置会自动编译原生桌面贴片和 Electron 应用，无需提前执行 `npm run build`。

## 构建安装包

执行完整构建并生成 Windows x64 NSIS 安装包：

```powershell
npm run dist
```

安装包输出到 `release/` 目录。

## 手动备份

导入时使用预览过的内容。替换数据前，应用会在用户数据目录中保存 `before-restore.json`，仅保留最近一次副本。要回退，可在高级设置中导入该文件。请在下次导入前另存需要长期保留的副本。

1. 打开应用的“设置”。
2. 展开“高级与数据管理”。
3. 点击“导出备份”，选择 JSON 文件的保存位置。

需要恢复时，在同一区域点击“导入备份”，核对备份内容后确认。**导入会替换当前全部数据，建议先导出当前数据。**

## 数据与隐私

任务数据保存在本机 SQLite 数据库中，不会上传。应用不提供账号或云同步；只有主动导出备份时，才会将数据写入你选择的备份文件。

## 许可证

本项目采用 [MIT License](LICENSE)。
