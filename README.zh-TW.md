<p align="center"><img src="assets/jimmcl-logo.png" width="104" alt="JimmCL"></p>

<h1 align="center">PCL-JimmCL</h1>

<p align="center"><a href="README.md">English</a> · <a href="README.zh-CN.md">简体中文</a> · <a href="README.zh-TW.md">繁體中文</a></p>

<p align="center"><strong>把自己想用的小功能塞進 PCL，慢慢改成順手的樣子喵</strong></p>
<p align="center"><a href="https://github.com/J1mmyGu0/JimmCL/releases/latest">GitHub 下載</a>　·　<a href="https://gitcode.com/J1mmyGu0/JimmCL/releases">GitCode 下載</a>　·　<a href="https://github.com/J1mmyGu0/JimmCL/issues">回報問題</a></p>
<p align="center"><a href="https://jimmcl.yjlt.top/">官方網站</a> · QQ 群 <strong>1135741043</strong></p>
<p align="center"><a href="LICENSE.md#简体中文版">JimmCL 原始碼授權 1.0</a> · <a href="docs/licenses/PCL-LICENSE">PCL 分發有限許可</a> · <a href="LICENSE.md">各元件適用哪份授權？</a></p>

Jimm Craft Launcher (JimmCL) 是由 **叶满径** 獨立維護的 Minecraft Java 版啟動器，部分程式碼和資源來自 **龙腾猫跃** 開發的 [Plain Craft Launcher](https://github.com/Meloong-Git/PCL)。**2.0 已將桌面介面移植到 Avalonia**，可以繼續使用原有的遊戲資料夾、存檔和版本隔離設定。

JimmCL 是非官方啟動器，與 Mojang 和 Microsoft 無關聯，也未獲其認可。

**[v2.0.006](https://github.com/J1mmyGu0/JimmCL/releases/latest) · Windows x64（EXE，.NET 10）· macOS（Apple 晶片和 Intel）· Linux x64 和 ARM64**

## v2.0.006 更新了什麼？

在**我的**裡查看截圖，在版本設定中管理存檔。遊戲當機時，啟動器會提供簡短分析。外部登入支援選擇角色，拖入的資源包會顯示包內格式喵

構築者已改用 [HTTPS](https://ddmine.qd.je/)。

<details>
<summary>Linux 該下載哪個檔案？</summary>

用 `uname -m` 查看處理器架構，`x86_64` 選 **x64**，`aarch64` 選 **ARM64**，所有版本都內含 .NET 10 喵

| 系統或使用方式 | 下載檔案 |
|---|---|
| Ubuntu、Debian | `.deb` |
| Fedora 等相容的 RPM 系統 | `.rpm` |
| Arch Linux、Arch Linux ARM | `.pkg.tar.zst` |
| 單一檔案執行 | `.AppImage`，先在檔案屬性中允許執行 |
| 可攜版，支援程式內更新 | `.zip`，完整解壓縮後執行 `./JimmCL` |

同名的 `.sha256` 檔案用來驗證下載。使用系統套件或 AppImage 時，建議將更新設為「僅通知」，有新版時安裝新套件或替換 AppImage 喵

</details>

[從 v1.3.007 到 v2.0.001，找朋友挖礦少問了哪三句話？（簡體中文）](docs/whats-new-v2.0.001.zh-CN.md)

<details>
<summary>Mac 提示「JimmCL 已損毀，無法打開」？查看修復指令</summary>

Mac 版尚未通過 Apple 公證。請先確認 ZIP 來自你信任的[專案發行頁面](https://github.com/J1mmyGu0/JimmCL/releases/latest)，且 SHA-256 與隨附的 `.zip.sha256` 檔案一致。解壓縮後將 `JimmCL.app` 拖到「應用程式」，在「終端機」貼上下面這行指令，按下 Return，再打開 JimmCL 喵

```sh
xattr -dr com.apple.quarantine "/Applications/JimmCL.app"
```

這行指令只會移除 JimmCL 的下載隔離標記，無法修復真正損毀的檔案。如果校驗值不符，或系統提示含有惡意軟體，請勿執行指令或打開應用程式。[查看 Apple 的安全說明](https://support.apple.com/zh-tw/102445)

</details>

![星空藍首頁，選了 Fabric 26.3，還有下載捷徑和樹屋施工備忘](assets/screenshots/avalonia/home.png)

## 常用功能，放在順手的地方

收合側邊欄後，仍能啟動遊戲、選擇版本和調整設定。從獨立的「新增卡片」視窗拖入線上好友、新聞和更新紀錄，想換順序就拖曳，不需要的可以個別關閉。也能用[自訂卡片編輯器](assets/screenshots/avalonia/editor.png)挑圖示、取標題，用支援的 XAML 標籤邊寫邊預覽喵

| 收合側邊欄後的首頁 | 挑選卡片 |
| :---: | :---: |
| ![保留頭像和啟動按鈕的精簡側邊欄](assets/screenshots/avalonia/compact.png) | ![獨立視窗裡的內建卡片和社群卡片](assets/screenshots/avalonia/cards.png) |

## 今晚誰在玩？

打開「社交 → 網路」，**綠色表示遊戲中，藍色表示在線上，灰色表示離線**。可以按右鍵置頂常一起玩的朋友、切換群組，或將成員清單移到獨立視窗。上線、開始遊戲、邀請和私訊都有可關閉的桌面通知喵

![Maple 正在玩 Fabric 26.3，可以申請加入](assets/screenshots/avalonia/network.png)

**網路功能仍在 Beta 階段。** 先和朋友加入同一個可信任的小藍盾（Radmin LAN）網路，再私下分享 JimmCL 群組邀請碼。一次只連線到目前選取的群組。直接連線時對方可能看到你的公用 IP，使用正版頭像會將公開的遊戲名稱分享給群組成員。

| 獨立成員視窗 | 一對一私訊 |
| :---: | :---: |
| <img src="assets/screenshots/avalonia/members.png" width="300" alt="置頂、遊戲中、線上和離線成員"> | <img src="assets/screenshots/avalonia/chat.png" width="300" alt="私訊內容和送達狀態"> |

- **私訊**採用端對端加密。雙方在線上時按 Enter 傳送。各群組的每段對話都會在這台電腦加密保留最近 100 則，重開後還能讀取，朋友離線時也會保留上次的頭像。
- **一起玩**需要相符的遊戲版本和載入器。房主分享遊戲版本、允許加入並將世界開放至區域網路後，啟動器會自動辨識連接埠。房主可以讓成員直接加入，也可以在[私訊中逐一確認](assets/screenshots/avalonia/approval.png)。

## 熟悉的工具都還在

- 從 Modrinth、CurseForge 和構築者找資源，管理本機 Mod、安裝世界、收藏 LittleSkin 外觀。Horizon 各實例的 Mod 分開管理，也能啟動已有的 Lunar Client 設定檔。
- [陶瓦](https://github.com/burningtnt/Terracotta) 連線和 Java 伺服器管理都在「社交」裡。需要 Lolia 轉發時請用自己的帳號。
- 可切換[原版藍與星空藍](assets/screenshots/avalonia/theme.png)，支援繁體中文、简体中文與 English。匯入偏好設定時會保留原始檔案，不會一併匯入登入憑證。

截圖使用範例玩家、對話與遊戲資料。社群卡片的內容取決於來源網站。Windows 更新使用 EXE。若提示缺少 Windows ZIP，請從發行頁面手動換一次新版 EXE。Mac 的 arm64（Apple 晶片）和 x64（Intel）壓縮檔內含 JimmCL.app 與執行階段，尚未通過 Apple 公證。三個平台都能直接搜尋 CurseForge 資源。小藍盾仍僅支援 Windows。回報問題前記得遮住邀請碼和帳號資訊喵

## 感謝

原作者 **龙腾猫跃** · [支持 PCL](https://meloong.com/afd/a/LTCat) · 協力開發者 **HerobrineXia**

感謝 MeloongCore、Terracotta（Burning_TNT）、EasyTier、BMCLAPI、MC 百科和所有貢獻者。J 圖示參考了 Patrick 的 PCL 六邊形圖示。[JimmCL 原始碼授權 1.0](LICENSE.md) 的適用範圍和上游署名見[授權與第三方聲明](LICENSING.md)。JimmCL 由叶满径獨立維護，遇到問題請在這裡回報喵
