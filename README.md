# 衣谷三国 · 战场人数

野战与攻守城的同场人数可以分开设置。两项默认都是双方合计 2000 人，范围 200–2000。

**[下载 v1.0.0 安装包](https://github.com/agent-robot-7/YiGuBattleSize/releases/download/v1.0.0/YiGuBattleSize-v1.0.0.zip)** · [版本记录](https://github.com/agent-robot-7/YiGuBattleSize/releases) · [完整使用说明](使用说明.md) · [安装包校验值](SHA256SUMS)

适用于《骑马与砍杀 II》单机版 v1.4.8 和衣谷三国 v0.3.1.0。非官方扩展，游戏、衣谷和所需前置均需自行安装。

## 安装与升级

1. 退出游戏和启动器，备份手动存档。如已安装旧版，将旧版模组目录移到游戏目录外。
2. 下载 `YiGuBattleSize-v1.0.0.zip`，将包内的 `Modules` 合入游戏根目录，检查 `Modules\YiGuBattleSize\SubModule.xml` 是否存在。
3. 保持衣谷三国及其前置已启用，在启动器中勾选本模组并排在衣谷三国之后。

请启用 Harmony、Mod Configuration Menu v5 及其前置，避免与其他调整战场规模或出兵流程的模组混用。

## 使用方法

在 **模组选项 → 衣谷 · 战场人数 → 同场人数上限** 修改数值，保存后下一场战斗生效。原版性能菜单仍可能显示 1000。

坐骑会占用额外名额。模拟中，双方步兵充足时可分配 2000 人，半数骑兵的样例为 1338 人和 670 匹马。超出的兵力沿用原有增援流程。

## 离线检查

通过 1776 项战斗模拟断言，核对 MCM 设置、衣谷两轮冲突检查及骑兵援军等待与恢复。实际帧率和长时间稳定性仍需实战确认。本次验证没有启动完整游戏或使用玩家存档。

## 从源码构建

GitHub 自动生成的 Source code 压缩包需要编译。请在 Windows 上安装 PowerShell 7 和 .NET Framework 4.x，进入源码目录执行以下命令。

```powershell
.\Build.ps1 -Test
```

默认从 Steam 安装目录读取本地游戏程序集。安装在其他位置时可给构建和相关测试脚本传入 `-Game` 指定游戏根目录。编译结果位于当前目录的 `Modules` 下。
