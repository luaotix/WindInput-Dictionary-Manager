<h1 align="center">
  <img src="desktop/brand.png" width="72" alt="WDM · WindInput Dictionary Manager"><br>
  清风输入法词库管理器
</h1>

<p align="center">
  WDM 集中管理<a href="https://github.com/huanfeng/WindInput">清风输入法</a>的词库和短语，支持跨库搜索、批量编辑和备份恢复。
</p>

<p align="center">
  <a href="https://github.com/luaotix/WindInput-Dictionary-Manager/releases/latest"><img src="docs/download.svg" width="196" align="middle" alt="下载便携版 · Windows x64"></a>　<a href="docs/usage.md"><strong>使用手册</strong></a>
</p>

![拼音词库中选中「星河」，右侧列出主词库、旧稿、文学补充和基础词库的收录情况](docs/images/browse.png)

勾选列表底部的「自动换行」即可查看完整的长词条和多行短语。词库和短语列表分别记住选择。

选中词条或短语，在右侧点「＋ 添加备注」即可写下用途。备注直接显示在条目下方，也能搜索。只有写过备注的条目才会在 WDM 个人目录中留下[备注记录](docs/usage.md#词条与短语备注)，清风词库文件保持原样。

在英文词库中添加 `vibe coding`，WDM 会保留词组中的空格，自动生成编码 `vibecoding`。

<p align="center"><sub>
  <a href="docs/usage.md#一词多码与补充编码">一词多码</a> · <a href="docs/usage.md#编码提示">编码检查</a> · <a href="docs/usage.md#词频与候选调整">候选调整</a> · <a href="docs/usage.md#编辑与恢复">保存记录</a> · <a href="docs/usage.md#窗口快捷键">快捷键</a>
</sub></p>

## 词库对比

按收录情况和编码差异[筛选词条](docs/usage.md#分类与对比)，再批量移动或删除。要调整权重，选中一条记录后点「编辑」。对比本身不会改写词库。

![「文学补充」的 5 条词中，3 条与其他词库同词同码，1 条仅编码不同，1 条独有](docs/images/compare.png)

## 短语模板 <sup>预览版</sup>

从[预制示例](docs/usage.md#短语模板)创建常用回复、日期和配对符号，也可为不同的短语分库设置默认模板。

<p align="center"><kbd>shd</kbd> → <code>收到</code> → <strong>好的，已经收到，谢谢！</strong></p>

![短语模板「显示简称，上屏全文」的示例、输入效果和函数说明](docs/images/phrase-templates.png)

## 使用 WDM

**独立版**　将[便携包](https://github.com/luaotix/WindInput-Dictionary-Manager/releases/latest)完整解压到可写目录，运行 `清风输入法词库管理器.exe`。

**WTM 内置版**　在[主题管理器](https://github.com/luaotix/WindInput-Theme-Manager#词库管理)的「设置 → 常规」中开启「词库管理」，无需另装 WDM。内置版与 WTM 共用 WebView2 环境，预先加载界面，首次进入词库管理或词库设置时读取词条。独立版仍在启动时读取词条。

<sub>运行环境　清风输入法 0.137.0-beta.2 或更高版本 · Windows x64 · .NET Framework 4.8 · WebView2 Runtime</sub>

## 清风输入法辅助工具系列

<table width="100%">
  <tr>
    <td align="center" valign="top" width="33%">
      <a href="https://github.com/luaotix/WindInput-Theme-Manager"><img src="docs/images/wtm.png" width="56" alt="清风输入法主题管理器"><br><sub>WTM</sub><br><strong>主题管理器</strong></a><br>
      <sub>预览与试打<br>制作与轮换</sub>
    </td>
    <td align="center" valign="top" width="33%">
      <img src="desktop/brand.png" width="56" alt="清风输入法词库管理器"><br>
      <sub>WDM</sub><br><strong>词库管理器</strong><br>
      <sub>跨库查词<br>短语管理</sub>
    </td>
    <td align="center" valign="top" width="300">
      <a href="https://github.com/luaotix/WindInput-Wanxiang-Updater"><img src="docs/images/wanxiang.png" width="56" alt="清风万象模型更新器"><br><sub>清风万象</sub><br><strong>模型更新器</strong></a><br>
      <sub>下载与更新<br>验证与调权</sub>
    </td>
  </tr>
</table>

<p align="center">
  <a name="复用说明"></a>
  <sub><a href="https://github.com/luaotix/WindInput-Dictionary-Manager/releases">版本记录</a> · <a href="docs/usage.md#便携版升级与找回数据">升级指南</a> · <a href="docs/development.md">开发说明</a> · <a href="LICENSE">许可</a> · <a href="LICENSES/">第三方声明</a></sub>
</p>
