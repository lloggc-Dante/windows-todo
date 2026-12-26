# 轻待办 · Windows Todo

[![Windows CI](https://github.com/lloggc-Dante/windows-todo/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/lloggc-Dante/windows-todo/actions/workflows/ci.yml)

轻待办是一款离线运行的 Windows 待办应用。在主窗口安排任务，在桌面贴片上随手记录和勾选。清单、备注和完成历史都保存在本机，无需注册账号。

![轻待办主窗口与示例任务](docs/main-window.png)

## 日常使用

- **快速记录**　选中清单，输入任务标题后按 Enter。之后可以补充备注和截止时间。
- **整理清单**　拖动任务调整顺序，在详情中切换所属清单。已完成的任务可以折叠，也可以撤销完成。
- **安排重复任务**　设置截止日期后，可选择每天、每周、每月或每年重复。完成当前任务后，下一次日期会自动更新。
- **设置提醒**　可在到期时或提前接收 Windows 通知。只设置日期时，应用使用设置中的默认提醒时间。需要后台提醒时，请让应用留在系统托盘中。
- **桌面贴片**　在设置中开启贴片，即可切换清单、添加和完成任务。贴片支持移动、调整宽度和拖动排序。

## 从源码运行

准备 Windows x64、Node.js 22 或 24、npm 和 .NET Framework 4.8。在 PowerShell 中运行以下命令。

```powershell
git clone https://github.com/lloggc-Dante/windows-todo.git
cd windows-todo
npm ci
npm run build:native-widget
npm run dev
```

修改 C# 贴片代码后，请重新编译贴片并重启应用。

## 项目结构

| 目录 | 职责 |
| --- | --- |
| [src/main](src/main) | Electron 主进程、SQLite 存储、重复规则、提醒调度和备份恢复 |
| [src/preload](src/preload) | 主窗口与主进程之间的通信接口 |
| [src/renderer](src/renderer) | Vue 3、TypeScript 和 Pinia 实现的主窗口 |
| [native-widget](native-widget) | C# 与 WPF 实现的原生桌面贴片 |
| [src/shared](src/shared) | 共享数据类型、日期校验与贴片通信协议 |
| [tests](tests) | 单元测试、端到端测试和打包配置检查 |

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

## 备份与恢复

默认数据目录为 `%APPDATA%\windows-todo`。JSON 备份包含清单、任务、完成历史和设置，请妥善保管。

导入时使用预览过的内容。替换数据前，应用会在用户数据目录中保存 `before-restore.json`，仅保留最近一次副本。要回退，可在高级设置中导入该文件。请在下次导入前另存需要长期保留的副本。

1. 打开应用的“设置”。
2. 展开“高级与数据管理”。
3. 点击“导出备份”，选择 JSON 文件的保存位置。

需要恢复时，在同一区域点击“导入备份”，核对备份内容后确认。**导入会替换当前全部数据，建议先导出当前数据。**

## 数据与隐私

任务数据保存在本机 SQLite 数据库中，不会上传。应用不提供账号或云同步；只有主动导出备份时，才会将数据写入你选择的备份文件。

## 许可证

本项目采用 [MIT License](LICENSE)。
