# Security Policy

## Supported Versions

| Version | Supported |
| --- | --- |
| 1.0.x | Yes |

## Reporting a Vulnerability

Please **do not** open a public GitHub issue for security vulnerabilities.

Instead, report vulnerabilities privately through one of the following channels:

1. **GitHub Private Vulnerability Reporting** (preferred):
   [Submit a security advisory](https://github.com/Sylinko/OpenDevTools.Avalonia/security/advisories/new)
2. **Email**:
   [contact@sylinko.com](mailto:contact@sylinko.com)

Include a clear description of the issue, affected version, reproduction steps, and potential impact. We will acknowledge your report as soon as possible and coordinate disclosure after a fix is available.

## Scope

OpenDevTools.Avalonia is an in-process developer diagnostic tool intended to be attached during development and debugging. Security reports are especially relevant for:

- Accidental secret exposure in **Copy for AI** redaction when default or strict redaction is enabled
- Unsafe file path or URI handling when exporting bundles or jumping to source files
- Package integrity or supply-chain issues affecting published NuGet releases

---

# 安全政策

## 支持的版本

| 版本 | 是否支持 |
| --- | --- |
| 1.0.x | 支持 |

## 漏洞上报方式

请**不要**在公开的 GitHub Issue 中披露安全漏洞。

请通过以下私密渠道上报：

1. **GitHub 私密漏洞报告**（推荐）：
   [提交安全公告](https://github.com/Sylinko/OpenDevTools.Avalonia/security/advisories/new)
2. **电子邮箱**：
   [contact@sylinko.com](mailto:contact@sylinko.com)

请在报告中包含问题描述、受影响版本、复现步骤及潜在影响。我们会尽快确认并协调修复与披露节奏。

## 关注范围

OpenDevTools.Avalonia 是用于开发与调试阶段的进程内诊断工具，我们重点关注以下安全问题：

- 在开启默认或严格脱敏模式时，**Copy for AI** 导出仍意外泄露敏感信息
- 导出诊断包或跳转源文件时的不安全文件路径或 URI 处理
- 影响 NuGet 发布包的完整性或供应链安全问题
