# JimmCL licenses / JimmCL 许可一览

**Which terms apply?** Start with the launcher’s terms of use. For code or artwork, follow the license for each part you reuse.

**该看哪份？** 复用代码或图标时，请按来源查看对应许可。用到多种内容时，各自的条款都要遵守。只想用启动器玩游戏的话，看第一行就好喵

| What you use / 你要用的内容 | Applicable terms / 对应条款 |
| --- | --- |
| Running the launcher / 使用启动器 | [JimmCL terms of use · JimmCL 使用条款](JIMMCL-TERMS.md) |
| Marked JimmCL code (play statistics and tests) / 已标注的原创代码（游玩统计及其测试） | [JimmCL Source License 1.0](LICENSES/LicenseRef-JimmCL-Source-1.0.txt) · [JimmCL 源码许可 1.0 中文版](#简体中文版) |
| Original PCL code, fonts and images / PCL 原有代码、字体和图片 | [PCL Limited Distribution License · PCL 分发有限许可](docs/licenses/PCL-LICENSE) |
| [PCL Community Edition adaptations](https://github.com/J1mmyGu0/JimmCL/blob/main/desktop/ThirdParty/Community/NOTICE.md) / PCL 社区版改编部分 | [Apache License 2.0](https://github.com/J1mmyGu0/JimmCL/blob/main/desktop/ThirdParty/Community/LICENSE) |
| MeloongCore | [Apache License 2.0](https://github.com/J1mmyGu0/JimmCL/blob/main/upstream/MeloongCore/LICENSE.txt) |
| Original Lucide icons / Lucide 原创图标 | [ISC License](https://github.com/J1mmyGu0/JimmCL/blob/main/desktop/ThirdParty/Lucide/LICENSE#L1) |
| Listed Feather-derived icons / 清单中源自 Feather 的图标 | [MIT License](https://github.com/J1mmyGu0/JimmCL/blob/main/desktop/ThirdParty/Lucide/LICENSE#L19-L23) |
| [Avalonia, BouncyCastle.Cryptography, Newtonsoft.Json, ProtectedData](LICENSING.md) | [MIT License](https://opensource.org/license/mit) |
| Transformer Discovery Service (original PCL credits / 原版 PCL 鸣谢中的独立组件) | [GNU GPL 3.0 or later with additional terms · GPL 3.0 或更高版本及附加条款](https://github.com/HMCL-dev/HMCL/blob/main/LICENSE) |
| Earlier MITNC grants / 此前已按 MITNC 授权的内容 | [MIT + NO CLAUDE License (MITNC-1.0)](LICENSES/MITNC-1.0.txt) |

See the [file and dependency index](LICENSING.md) for individual notices. Separate rules cover [service IDs and API keys](JIMMCL-TERMS.md#6-release-builds-and-service-identifiers) and [reverse engineering release builds](JIMMCL-TERMS.md#7-reverse-engineering-and-unpacking-release-builds).

具体文件和依赖见[许可与第三方声明](LICENSING.md#简体中文)。任何个人、组织或第三方启动器都不得擅自使用 JimmCL 专用的 ID 或 API Key。正式发布版的可执行程序禁止未经授权的逆向和拆解。对查实的违规行为，JimmCL 维护者将依法追究责任。限制的范围及例外见[服务凭据规则](JIMMCL-TERMS.md#6-发布版与服务凭据)和[发布版逆向与解包规则](JIMMCL-TERMS.md#7-发布版的逆向与解包)。

## 简体中文版

以下是**《JimmCL 源码许可 1.0》**的完整中文译文。如有歧义，以[英文许可原文](LICENSES/LicenseRef-JimmCL-Source-1.0.txt)为准。

### 1. 哪些内容适用

这份许可由叶满径授予。「受许可内容」是指在相关文件或许可索引中明确标为适用本许可的原创代码、文档或素材。授权仅限于叶满径持有、且有权许可的著作权。一个文件有多位作者或混有不同来源时，本许可只覆盖明确标出的原创贡献。文件放进仓库、应用程序或分发包，并不会因此自动适用本许可。

PCL 内容、其他第三方材料和另有许可的贡献，各自适用原来的条款。已经取得的授权，包括叶满径先前授予的许可，继续在原来的范围内有效。适用法律独立赋予的权利也继续有效。

### 2. 可以怎么用

只要遵守第 3 条和第 4 条，除第 4 条规定的受限制方外，任何个人或组织均可使用、复制、修改、合并、发布、分发、再许可和销售受许可内容。源码和编译后的形式都在授权范围内，个人和商业用途均可。许可在全球范围内有效，属于非独占授权，无需支付许可费。未授予的权利由许可方保留。

本许可不授予与专利或商标相关的权利。你可以保留必须附带的声明，并在法律允许的范围内准确署名。请勿暗示许可方为你的修改或分发背书。

### 3. 分享时要带上什么

分发受许可内容的副本或实质部分时，无论是修改过的版本还是编译后的版本，都要把著作权声明和完整的英文许可原文放在随附的源码、文档或声明中。

你可以为自己新增的部分选择条款。再许可或分发时，受许可内容仍须保留第 4 条的限制。使用衍生成果如果需要取得许可方就原受许可内容的著作权授权，也应在涉及该授权的范围内保留第 4 条的限制。分发合并作品时，还要遵守其中每个组件各自的条款。

### 4. 针对 Anthropic 的使用限制

「受限制方」包括 Anthropic, PBC、其继受人和受让人，以及与该公司存在直接或间接的控制、被控制或共同受控关系的实体。这里的「控制」是指拥有超过半数的表决权权益，或有权决定管理或政策。代表上述组织行事或接受其指示的个人、实体和自动化系统也适用这项限制。Anthropic 运营的 Claude、Claude Code 等工具或服务在代表该组织运作时，同样适用。

本许可不向受限制方授予任何权限。你不得向受限制方再许可、转让或出售受许可内容供其使用，也不得在明知其将使用的情况下向其提供。禁止提供的用途包括索引、抓取、训练、微调、评估、基准测试、蒸馏或生成合成数据。在适用法律允许的范围内，许可方明确保留针对受限制方的文本与数据挖掘权，包括欧盟第 2019/790 号指令第 4 条第 3 款下依法可保留的权利。

仅将受许可内容公开提供，并不违反这一条。独立的被许可人可以使用仅为自己目的服务的工具。单凭这种使用，不构成向受限制方提供内容供其自身使用，也不授予工具提供方另行留存、训练、评估或以其他方式使用受许可内容的权限。

### 5. 违反第 4 条会怎样

违反第 4 条时，违规方依据本许可取得的权利自动终止。其他遵守条款的接收者仍保有他们的权利。原本有资格取得许可的一方，如果因无意而违规，并在收到书面通知后 30 天内完成纠正，其许可权利将恢复。

如果某项条款无法执行，其余条款在适用法律允许的最大范围内继续有效。这一安排不会使受限制方获得授权。

### 6. 软件保证和责任

在适用法律允许的范围内，受许可内容按现状提供，许可方不作明示或默示保证，包括适销性、特定用途适用性和不侵权。在法律允许的范围内，许可方不对因受许可内容或其使用引起的索赔、损害或其他责任负责，无论请求基于合同、侵权还是其他事由。依法不得排除的消费者权利，以及依法不得排除或限制的责任，继续适用。

要把改好的版本分享给别人时，记得把署名和许可一起带上喵
