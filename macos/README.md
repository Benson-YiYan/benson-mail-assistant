# 邮件小秘书 · Mac

[English](README.en.md) · [Español](README.es.md) · [完整功能与限制](../README.md) · [最新安装包](https://github.com/Benson-YiYan/benson-mail-assistant/releases/latest)

## 安装

当前正式版提供 Apple Silicon（M 系列）安装包，需要 macOS 14+。下载 `BensonMail-Mac-AppleSilicon-….dmg`，打开后将应用拖入“应用程序”。当前 Release 没有新版 Intel Mac 安装包。无需安装 Python 或 Homebrew；应用未使用 Developer ID 签名或 Apple 公证，首次运行请核对来源并按系统提示操作。

已有版本可按安装向导或系统提示更新。每次发布附带更新说明和 SHA256 校验文件；不要仅凭文件名判断来源。Codex CLI / DeepSeek Harness 需自行安装配置，API 模式不需要它们。

EML 单封/批量导出、导入模板发信，以及 memory.md / agent.md 和记忆三态控制，见[共享功能说明](../README.md)。


## 配置与回复

首次向导可配置邮箱和 AI。Gmail 浏览器登录使用 Gmail API，应用专用密码使用 IMAP / SMTP；Outlook 浏览器授权包含 IMAP 收信和 SMTP 发信权限，组织账号仍可能受管理员策略限制。邮箱连接测试不等于所有发送功能均已验证。小秘书复用“AI 服务”配置，Gmail AI 功能需要逐账号同意。

Codex 模型从本机 CLI 的 `app-server model/list` 获取：下拉框显示名称、保存模型 ID，思考等级按所选模型提供的列表显示；可选择“使用 CLI 默认模型”，也可刷新列表。旧配置中不在当前列表的模型会标为“未验证”，不会静默换掉。列表获取失败会显示错误；列出的模型仍可能受账号权限限制。“测试 AI 连接”会用已保存的渠道、模型和适用的思考等级发送简短实际请求，沿用对话调用路径，不再只检查登录状态；测试会产生实际请求，可能消耗额度。

错误会单独弹窗展示，支持复制完整诊断；状态栏仅保留运行状态。持续重试的同一监听故障会去重，恢复成功后再次发生才重新提醒。后台检查的诊断信息仍保留在运行记录中；没有服务器响应时不会编造 HTTP 状态码。

报告“回复”打开就填入收件人和主题（优先 Reply-To），手写正文后可以保存或确认发送，无需先生成 AI 草稿，也支持添加附件。来信自动回复可以使用 AI 或固定自定义文本；关闭“自动回复前提醒”后可自动发信。小秘书操作是否直接执行由其审批设置决定。

## 功能与数据

报告搜索、全选和批量操作、HTML 原文、链接、对邮件提问、小秘书、工作区、文件生成、规则审批及各项能力边界，统一见[项目完整 README](../README.md)，避免平台说明与共享功能说明不一致。

运行记录按从新到旧显示。启动时会分别裁剪主后台日志和错误日志，各保留最新 500 行；这不是按 14 天删除，也不是所有日志文件实时固定为 500 条。

卸载提供“保留小秘书对话和工作区”，并有独立的报告及配置保留选项。默认保留报告、小秘书对话和工作区，配置默认不保留；“对邮件提问”的聊天记录不在这个对话保留选项内。重要资料请先导出。删除本地报告不会删除服务器邮件；“移到邮箱垃圾箱”会修改服务器原邮件。

## 进一步阅读

[在线使用指南](https://benson-yiyan.github.io/benson-mail-assistant/guide/) · [构建与测试](docs/DEVELOPMENT.md) · [隐私政策](https://benson-yiyan.github.io/benson-mail-assistant/privacy.html) · [问题反馈](https://github.com/Benson-YiYan/benson-mail-assistant/issues)
