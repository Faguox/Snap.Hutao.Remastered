# 本地工具箱精简分支说明

## 基线与分支

- 上游基线：`RooobinYe/Snap.Hutao.Remastered`，commit `f57247101ef0eeb1ef8f7c1f734856e26bef510e`
- 工作分支：`toolbox/lean-core`
- 本分支不修改 Fork 的 `main`。

## 当前保留

- 原神标准启动链：游戏生命周期、渠道选项/资源转换、本地账号身份切换、标准 Windows 进程启动。
- 启动页中的游戏路径、本地账号、渠道和标准启动参数。
- 主界面中的祈愿记录入口和本地 SQLite 归档。
- 通过游戏 WebView2 缓存的 `webCaches/.../Cache/Cache_Data/data_2` 读取 authkey；多个缓存文件按最后修改时间选择最新文件。
- 祈愿记录本地统计、缓存刷新和 UIGF JSON 导入/导出。
- 新增本地 `.xlsx` 导出：角色活动、武器活动、集录、常驻、新手五张工作表；字段为时间、名称、类型、星级、累计、保底、备注。祈愿类型 400 合并到角色活动页并标注 `wish2`。

## 当前禁用与物理移除

- Sentry 初始化与日志 Provider：保留兼容接口但不启动遥测；改为本地脱敏文件日志（输出到测试数据目录 `Logs/`）。
- 自动更新检查、下载和安装：更新服务改为空操作，并移除设置页中的无效检查更新入口。
- 已实质性物理删除代码、资源与包依赖：
  - AI / AccountInsights / Charts 全套模块与 `Microsoft.Agents.AI.*` 包；
  - Plugin SDK 宿主、插件页面与项目引用；
  - Quartz 后台任务调度器与 `Quartz` 包；
  - 禁用 Island 注入组件与 12.2 MB `Resource/TeachingTip` 资源。
- SToken 与手动 authkey 输入 Provider；只保留游戏 WebView 缓存来源。
- Beyond/UGC 祈愿模式。
- Hutao Cloud 祈愿上传、取回、删除及云端统计：服务接口保留兼容形态，但方法会抛出禁用异常，不发起远端请求。

## 网络与隐私边界

- 本地祈愿记录保存在本机 SQLite；不会通过 Hutao Cloud 上传。
- 刷新祈愿记录仍须使用缓存中的 authkey 请求 HoYoverse 官方祈愿接口。这是拉取记录所必需的官方服务请求，不等于把本地归档上传给第三方。
- 应用仍会下载公开游戏元数据；这些是入站更新，不是用户数据上传。
- 紧凑 WebView2 小窗保持原样。用户在 WebView2 中打开网站时，该网站仍可按浏览器正常机制接收用户主动提交的数据。

## 验证状态与剩余工作

- 已做 GitHub 文件级静态复核：关键 XAML 标签结构平衡，祈愿页不再引用已移除的 Beyond、云端、SToken 和手动输入成员。
- 尚未在 Windows/.NET 11/WinUI 3 环境完成编译或运行测试；当前工作环境没有可用的 .NET/MSBuild 工具链，GitHub Actions 也未返回此分支的构建运行。因此不要把此分支视为已通过构建验证的发布包。
- 这轮主要收缩入口和运行路径；原仓库其他页面、资源、服务源文件及部分 NuGet 依赖尚未全部物理删除。安装包体积优化需要在完成引用审计和 Windows 构建验证后继续做。
