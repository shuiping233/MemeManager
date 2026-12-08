# 快速上手

欢迎使用 **MemeManager**。这是一款基于 .NET 10 与 WinUI 3 的本地表情包管理工具，重点解决三件事：快速导入、顺手整理、随取随用。

![MemeManager 主界面](/images/image-main-window.webp)

## 系统要求

- Windows 10 1809 及以上，或 Windows 11
- 发布包分为两种：
  - 文件名带 `runtime`：已内置 .NET 运行时与 Windows App Runtime，解压即用
  - 不带 `runtime`：体积更小，需要系统已安装 [Windows App Runtime] 和 [.NET 10 桌面运行时]

如果缺少运行时，程序启动时会弹窗提示，并给出对应的下载入口。

## 下载

前往以下任一页面下载最新版本：

- [GitHub Releases](https://github.com/shuiping233/MemeManager/releases/latest)
- [CNB Releases](https://cnb.cool/shuiping233/MemeManager/-/releases)

## 安装与启动

1. 解压压缩包到任意目录，或按发布页说明运行安装程序。
2. 运行 `MemeManager.exe`。
3. 首次启动会自动创建数据目录，默认位置为 `%USERPROFILE%\Pictures\MeMeManagerData`。

:::tip 提示
关闭主窗口只会隐藏到系统托盘，程序仍在后台待命。要彻底退出，请使用托盘菜单中的「退出」，或设置页里的「退出程序」。
:::

## 第一次使用

1. 把图片拖进主窗口，或复制图片后按 `Ctrl`+`V` 导入。
2. 在左侧新建分类，把图片拖进分类整理。
3. 把光标放到聊天输入框后单击图片发送，或直接把图片拖到聊天窗口。
4. 按 `Ctrl`+`Alt`+`.` 随时呼出主窗口，组合键可在设置中修改。

接下来可以阅读[主界面与基础操作](/guide/basics)，或直接查看[快捷键](/guide/shortcuts)。

[Windows App Runtime]: https://learn.microsoft.com/zh-cn/windows/apps/windows-app-sdk/downloads
[.NET 10 桌面运行时]: https://dotnet.microsoft.com/zh-cn/download/dotnet/10.0
