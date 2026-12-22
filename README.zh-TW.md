<p align="center"><img src="assets/jimmcl-logo.png" width="104" alt="JimmCL"></p>

<h1 align="center">PCL-JimmCL</h1>

<p align="center"><a href="README.md">English</a> · <a href="README.zh-CN.md">简体中文</a> · <a href="README.zh-TW.md">繁體中文</a></p>

<p align="center"><strong>把自己想用的小功能塞進 PCL，慢慢改成順手的樣子喵</strong></p>
<p align="center"><a href="https://github.com/J1mmyGu0/JimmCL/releases/latest">GitHub 下載</a>　·　<a href="https://gitcode.com/J1mmyGu0/JimmCL/releases">GitCode 下載</a>　·　<a href="https://github.com/J1mmyGu0/JimmCL/issues">回報問題</a></p>

JimmCL 是**叶满径**基於**龙腾猫跃**的 [Plain Craft Launcher](https://github.com/Meloong-Git/PCL) 獨立維護的第三方改版，適用於 Windows 上的 Minecraft Java 版。

## 今晚想一起玩？

想把**單人世界**分享給好友？進遊戲按 Esc，選擇「開放至區域網路」。回到 JimmCL 的「連線」頁建立[陶瓦](https://github.com/burningtnt/Terracotta)房間，把邀請傳給好友。收到邀請的朋友貼上整段訊息就能加入，不用自己找出房間代碼喵

![陶瓦連線，貼上邀請加入房間或開放自己的單人世界](assets/screenshots/rooms.png)

第一次連線會自動下載並驗證陶瓦。連線時記得讓啟動器保持執行，進出遊戲時它會照看好房間。舊版專用邀請碼和手動節點設定已經停用。

## 想幫朋友架個伺服器？

到 **連線 → 伺服器 → 新建伺服器**，選好版本、連接埠和記憶體，閱讀並同意 Minecraft EULA 就能開服。JimmCL 會幫你準備伺服器檔案和 Java，支援原版、Fabric、Paper、Forge、NeoForge，也可以使用能獨立執行的 JAR。

| 新建伺服器 | 用 Lolia 分享公開位址 |
| :---: | :---: |
| ![選擇伺服器核心、版本和連線方式](assets/screenshots/server.png) | ![使用服主自己的 Lolia 帳號選擇 TCP 通道](assets/screenshots/lolia.png) |

- **傳房間代碼**　開服後建立陶瓦房間，跟單人連線一樣邀請好友。
- **傳公開位址**　選擇 [Lolia](https://lolia.link/) 映射，登入時會自動複製裝置碼。用自己的帳號授權，選取指向伺服器連接埠的 TCP 通道並啟動轉發。流量計入服主自己的帳號，建議開啟白名單。登入憑證會在本機加密儲存，隨時可以登出。
- **管理自己的世界**　看主控台、傳送指令、開啟伺服器資料夾，停服後還能改人數、難度、遊戲模式、PvP、白名單和伺服器描述。封存的伺服器會移到 `JimmCL/Servers/Archive`。

## 外掛程式該放在哪個資料夾來著？

在 **資源 → 伺服器外掛程式** 選好檔案，JimmCL 會列出相容的伺服器，優先選取你剛才管理的那台，或最近成功啟動的相容伺服器。也可以另存新檔。

![外掛程式管理頁支援搜尋、批次啟用、停用和刪除](assets/screenshots/plugins.png)

Paper 和已有外掛程式目錄的自訂伺服器都能用「外掛程式管理」。可以搜尋、從檔案安裝、下載新外掛程式，或者一次選取好幾個，批次啟用、停用、移到資源回收筒。更動現有外掛程式前記得先停服喵

## 右下角的小圓球也有新工作了

忘記房間代碼了？點開小圓球就能複製。伺服器位址、Lolia 公開位址和下載工作也都在這裡。連啟動器自己的更新也能看進度、取消下載。

![小圓球裡的連線工作、複製位址和下載進度](assets/screenshots/tasks.png)

標題列平時只露出小圖示，滑鼠移過去，名字就探出頭來啦。藏起幾個入口，剩下的也會乖乖置中喵

![標題列滑鼠懸停動畫](assets/screenshots/navigation.gif)

## 還有這些順手的小功能

- **找資源**　可以一起搜尋 CurseForge、Modrinth 和構築者模組庫，也能單獨選來源。安裝世界時會解壓縮並找到真正的存檔目錄，再放進 `saves`。
- **換種玩法**　直接下載、啟動用 Rust 編寫的 Horizon，首次啟動會準備所需遊戲檔案和執行環境。每個實例的存檔與模組獨立儲存，支援瀏覽和安裝 Horizon 內容模組。也能下載官方 Lunar Client 安裝程式，啟動已儲存的 Lunar 設定檔。
- **換身衣服**　搜尋 LittleSkin、匯入和重新命名外觀，到衣櫃看看正反面的立體預覽，還能裝備或卸下微軟帳號裡的 Java 版披風。
- **按喜好調整**　简体中文、繁體中文和 English 隨時切換，內建教學也有翻譯。啟動器和伺服器 MOTD 可以分別選字型。
- **從 PCL 搬家**　到「更多 → 資料移轉」預覽並匯入偏好設定、背景、音樂和首頁，匯入後立即生效。需要搬遊戲時，可以勾選將 `.minecraft` **移動**到 `JimmCL/Minecraft`。帳號和登入憑證不會匯入。
- **百寶箱與更新**　回聲洞會逐字揭曉留言。清理遊戲垃圾前可以先看清單。更新支援背景下載、結束程式後安裝，更新前後都能看這版改了什麼。

<details>
<summary>使用前的小提醒</summary>

Horizon 檔案儲存在 `.horizionminecraft`。連線到需要線上驗證的伺服器仍須登入 Horizon 帳號，原生模組仍需 Horizon 的建置工具。獨立微軟應用測試版已停止維護，正式版沿用 v1.0.18 的微軟登入設定。

畫面使用範例帳號、伺服器和外掛程式。更多細節見[功能說明](official-port/FEATURES.md)。

</details>

## 感謝

原作者 **龙腾猫跃** · [支持 PCL](https://meloong.com/afd/a/LTCat) · 協力開發者 **HerobrineXia**

感謝 MeloongCore、Terracotta（Burning_TNT）、EasyTier、BMCLAPI、MC 百科和所有貢獻者。J 圖示參考了 Patrick 的 PCL 六邊形圖示。保留原始署名和[授權條款](LICENCE)。JimmCL 由叶满径獨立維護，遇到問題請在這裡回報喵
