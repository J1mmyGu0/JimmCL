<p align="center"><img src="assets/jimmcl-logo.png" width="104" alt="JimmCL"></p>

<h1 align="center">PCL-JimmCL</h1>

<p align="center"><a href="README.md">English</a> · <a href="README.zh-CN.md">简体中文</a> · <a href="README.zh-TW.md">繁體中文</a></p>

<p align="center"><strong>把自己想用的小功能塞進 PCL，慢慢改成順手的樣子喵</strong></p>
<p align="center"><a href="https://github.com/J1mmyGu0/JimmCL/releases/latest">GitHub 下載</a>　·　<a href="https://gitcode.com/J1mmyGu0/JimmCL/releases">GitCode 下載</a>　·　<a href="https://github.com/J1mmyGu0/JimmCL/issues">回報問題</a></p>

JimmCL 是 **叶满径** 基於 **龙腾猫跃**的 [Plain Craft Launcher](https://github.com/Meloong-Git/PCL) 獨立維護的第三方改版，適用於 Windows 上的 Minecraft Java 版。

**從 PCL 搬過來，先試哪一個？** 想開荒，先挑一張地圖。想換個造型，去衣櫃逛一圈。想找朋友一起玩，單人世界也能開房間喵

[用戶端](#clients) · [資源與世界](#resources) · [外觀與披風](#skins) · [連線](#rooms) · [架服與外掛程式](#servers) · [資料移轉](#move) · [介面與語言](#look) · [百寶箱](#tools) · [軟體更新](#updates)

![「聖誕夜」的標題列飄起了雪。游標移到 JimmCL 上時，標誌向右滑動，展開為 PCL-JimmCL。接著依序展開啟動、資源、連線、設定和更多。](assets/screenshots/title-snow-1.3.001.gif)

### 和原版 PCL 相比

這裡以 JimmCL 採用的 [PCL 2.99.1.1 公開原始碼](https://github.com/Meloong-Git/PCL/tree/827f9a387edb6b54df53ed1edc0c1e07504c7b93) 為準。Java 版啟動、微軟登入、Java 管理、版本隔離、一般模組管理和整合包匯出沿用 PCL。下表列出 JimmCL 在這些基礎上新增或改過的部分。

| 想做什麼 | JimmCL 多了什麼 |
| --- | --- |
| 換個用戶端 | Horizon 下載、多實例、專用模組管理，以及 Lunar 設定檔啟動和模組管理 |
| 找資源 | 構築者與另外兩站一起搜尋，世界直接安裝，外掛程式依伺服器選擇，LittleSkin 外觀可存進衣櫃 |
| 和朋友玩 | 陶瓦房間、本機 Java 伺服器、Lolia 連接埠轉發，右下角隨時複製位址 |
| 帶走自己的設定 | 資料獨立儲存，原 PCL 設定可預覽匯入，遊戲目錄可選擇直接移動 |
| 調整介面 | 三種介面語言、獨立地區格式、雙字型、伺服器 MOTD 預覽和動態導覽列 |
| 日常使用 | 補回公開原始碼中缺少的百寶箱功能，提供獨立更新、備份和整合包發佈支援 |

> 以下是 JimmCL 在 Windows 上實際執行的畫面。三站搜尋、世界清單、Horizon 目錄、連線和伺服器示範使用範例資料。圖中的專案、位址和下載次數僅供示意，點圖就能看大圖喵

<a name="clients"></a>

## 同一個版本，想玩兩種存檔？

**資源 → Horizon** 可以瀏覽 Windows x64 的每日建置版。選一個下載，再到「啟動 → 版本選擇」裡找到它。第一次啟動會補齊缺少的 Minecraft 遊戲檔案、函式庫、資源和 Java 25，準備期間可以查看進度或取消。Horizon 本身是用 Rust 寫的用戶端。

| Horizon 實例概覽與資料夾捷徑 | Lunar Client 安裝狀態與官方下載入口 |
| :---: | :---: |
| ![Horizon 實例概覽與資料夾捷徑](assets/screenshots/horizon.png) | ![Lunar Client 安裝狀態與官方下載入口](assets/screenshots/lunar.png) |

- **再裝一份**　同一建置版本可以重複安裝。一份玩生存、一份測試模組，各有各的存檔和模組，共用準備好的資源。可以重新命名、加入收藏、開啟版本或遊戲目錄。刪除版本時保留存檔和模組，刪除該版本最後一個實例時才清理共用資源。
- **替 Horizon 裝模組**　在「資源 → Horizon Mod」按名稱、分類篩選，翻頁、看詳情、選版本安裝。到實例的「Mod 管理」裡多選啟用、停用或刪除。下圖示範搜尋 `Zoom` 再重設條件。
- **啟動前留意**　檔案放在 `.horizionminecraft`。Horizon 僅支援使用擁有 Minecraft 的微軟帳號正版登入。內容模組可以直接安裝，原生模組只能瀏覽和查看版本，安裝要用 Horizon Launcher 的 Rust 工具鏈。

![在 Horizon Mod 的範例目錄中篩出 Zoom 再恢復完整清單](assets/screenshots/search.gif)

**資源 → Lunar** 可以下載並開啟官方安裝程式、重新整理安裝狀態。在 Lunar Client 中建立設定檔，回到 JimmCL 的版本選擇頁就能讀取、選取和啟動。概覽裡可以看官方版本說明，模組管理沿用熟悉的清單，下載模組時能找到該設定檔的目錄。沒有目錄時先在 Lunar 裡啟動一次。頁面也提供第三方工具 NoMoreLunarPlus 的專案連結，修改 Lunar 會使原簽章失效。

<a name="resources"></a>

## 地圖下載好了，怎麼進遊戲？

| 「全部」裡以同一份清單顯示三個模組來源 | 搜尋 CurseForge 世界並選擇遊戲版本安裝 |
| :---: | :---: |
| ![「全部」裡以同一份清單顯示三個模組來源](assets/screenshots/mods.png) | ![搜尋 CurseForge 世界並選擇遊戲版本安裝](assets/screenshots/world.png) |

**找模組**　「資源 → Mod」的「全部」會一起搜尋 CurseForge、Modrinth 和構築者。也可以單選來源，按名稱、版本、載入器和類型篩選。構築者使用同一套專案詳情、版本分組和下載清單，重新開啟詳情會重新整理版本。正式版已設定好這個唯讀來源。

**裝世界**　到「資源 → 世界」找到地圖，開啟詳情，選檔案再選目標遊戲版本。JimmCL 下載到暫存目錄，解壓縮後依 `level.dat` 找到真正的世界資料夾，放進該版本的 `saves`。開啟遊戲的「單人遊戲」就能找到了喵

以上圖的「燈塔群島」和「雪原車站」為例。一個 ZIP 裡可以有多張地圖，外面多包一層資料夾也沒關係。重複安裝會替新資料夾加上序號，原存檔留在原處。

```text
collection/灯塔群岛/level.dat  →  saves/灯塔群岛/level.dat
collection/雪原车站/level.dat  →  saves/雪原车站/level.dat
再次安裝燈塔群島                →  saves/灯塔群岛 (2)/level.dat
```

<a name="skins"></a>

## 下載了好多外觀，今天穿哪件？

| LittleSkin 搜尋結果與正反面預覽 | 衣櫃裡的立體預覽、重新命名和更換外觀 |
| :---: | :---: |
| ![LittleSkin 搜尋結果與正反面預覽](assets/screenshots/skin.png) | ![衣櫃裡的立體預覽、重新命名和更換外觀](assets/screenshots/wardrobe.png) |

1. **資源 → 外觀**　按名稱搜尋 LittleSkin，依收藏或時間排序。點進詳情能看作者、模型和原站，也可以下載 PNG、加入衣櫃或直接套用。
2. **啟動 → 正版帳號 → 衣櫃**　匯入本機外觀，切換 Steve 粗手臂或 Alex 細手臂，查看正反面、重新命名、開啟所在目錄。更換前會備份目前的外觀，原本使用預設外觀的也會記下來。
3. **衣櫃 → 披風**　登入對應的微軟帳號，重新整理並預覽已有的 Java 版披風，挑一件裝備，或者取下來。更換外觀和披風會變更該帳號的遊戲造型。

<a name="rooms"></a>

## 單人世界還能臨時加個座位嗎？

想把**單人世界**分享給好友？進遊戲按 Esc，選擇「開放至區域網路」。回到 JimmCL 的「連線」頁建立[陶瓦](https://github.com/burningtnt/Terracotta)房間，把邀請傳給好友。收到邀請的朋友貼上整段訊息就能加入，不用自己找出房間代碼喵

![陶瓦連線，貼上邀請加入房間或開放自己的單人世界](assets/screenshots/rooms.png)

第一次連線會自動下載並驗證陶瓦。連線時記得讓啟動器保持執行，進出遊戲時它會照看好房間。舊版專用邀請碼和手動節點設定已經停用。

可以設定連線暱稱、查看房間成員。加入後到遊戲的「多人遊戲」選擇區域網路世界，或者複製位址直接連線。房主可以關閉房間，成員可以單獨離開。

<a name="servers"></a>

## 想讓大家進同一台伺服器？

### 選擇伺服器核心與連線方式

到 **連線 → 伺服器 → 新建伺服器**，選好版本、連接埠和記憶體，閱讀並同意 Minecraft EULA 就能開服。JimmCL 會幫你準備伺服器檔案和 Java，支援原版、Fabric、Paper、Forge、NeoForge，也可以使用能獨立執行的 JAR。

| 新建伺服器 | 用 Lolia 分享公開位址 |
| :---: | :---: |
| ![選擇伺服器核心、版本和連線方式](assets/screenshots/server.png) | ![使用服主自己的 Lolia 帳號選擇 TCP 通道](assets/screenshots/lolia.png) |

- **傳房間代碼**　開服後建立陶瓦房間，跟單人連線一樣邀請好友。
- **傳公開位址**　選擇 [Lolia](https://lolia.link/) 映射，登入時會自動複製裝置碼。用自己的帳號授權，選取指向伺服器連接埠的 TCP 通道並啟動轉發。流量計入服主自己的帳號，建議開啟白名單。登入憑證會在本機加密儲存，隨時可以登出。
- **管理自己的世界**　看主控台、傳送指令、開啟伺服器資料夾，停服後還能改人數、難度、遊戲模式、PvP、白名單和伺服器描述。封存的伺服器會移到 `JimmCL/Servers/Archive`。

伺服器預設開啟正版驗證。主控台能看啟動記錄，也能輸入指令。伺服器、存檔和模組目錄都能從管理頁開啟。要換核心或版本時，請另建一台伺服器。

### 外掛程式該放在哪個資料夾來著？

在 **資源 → 伺服器外掛程式** 選好檔案，JimmCL 會列出相容的伺服器，優先選取你剛才管理的那台，或最近成功啟動的相容伺服器。也可以另存新檔。

![外掛程式管理頁支援搜尋、批次啟用、停用和刪除](assets/screenshots/plugins.png)

Paper 和已有外掛程式目錄的自訂伺服器都能用「外掛程式管理」。可以搜尋、從檔案安裝、下載新外掛程式，或者一次選取好幾個，批次啟用、停用、移到資源回收筒。更動現有外掛程式前記得先停服喵

外掛程式可以從 CurseForge 和 Modrinth 取得。例如剛在管理 Paper 伺服器，點「下載新外掛程式」，下載時就能選回這台。安裝後再到管理頁檢查哪些已啟用。

### 切到別的頁面，連線狀態去哪看？

忘記房間代碼了？點開小圓球就能複製。伺服器位址、Lolia 公開位址和下載工作也都在這裡。連啟動器自己的更新也能看進度、取消下載。

![小圓球裡的連線工作、複製位址和下載進度](assets/screenshots/tasks.png)

<a name="move"></a>

## 想先試試，原來的 PCL 怎麼辦？

JimmCL 的設定、快取、登入資訊和實例設定獨立儲存。兩邊如果選了同一個遊戲目錄，裡面的模組和存檔仍然共用。

![更多裡的資料移轉，先預覽，再決定是否移動遊戲目錄](assets/screenshots/migration.png)

- **只帶走習慣**　開啟「更多 → 資料移轉」，選擇原來的 `PCL` 資料夾，先點「預覽移轉」。支援偏好設定、遊戲目錄路徑、背景、音樂、首頁、標題圖片和自訂提示。已有設定和同名檔案優先保留，帳號和權杖不會匯入。匯入後立即生效。
- **遊戲也一起搬**　關閉遊戲、其他啟動器和下載工作，勾選移動選項再確認。它會把同一磁碟的 `.minecraft` **直接移到** `JimmCL/Minecraft`，原路徑不再保留一份。跨磁碟或目標已有遊戲資料會略過移動，保留原目錄。
- **分享整合包**　匯出時如果選擇附帶啟動器，包裡會帶上目前的 `JimmCL.exe`、使用條款和第三方聲明。接收方自己確認條款。想匯出 `.mrpack` 時請取消勾選啟動器。

<a name="look"></a>

## 想用英文介面，日期還按自己的習慣顯示？

| 介面語言和地區格式分別選擇 | 「原版藍」和「聖誕夜」佈景主題與兩套字型預覽 |
| :---: | :---: |
| ![介面語言和地區格式分別選擇](assets/screenshots/language.png) | ![「原版藍」和「聖誕夜」佈景主題與兩套字型預覽](assets/screenshots/fonts-christmas-eve.png) |

- **設定 → 語言**　跟隨系統，或選简体中文、繁體中文、English。地區格式另選中國大陸、台灣、美國或英國。內建說明和教學也有翻譯，自己的實例名稱不會跟著變。
- **設定 → 個人化**　全域字型和伺服器 MOTD 字型可以分開設，也能還原預設值。填入 Java 伺服器位址，點「讀取伺服器 MOTD」就能預覽。首次啟動時預設使用「聖誕夜」，也可以在這裡換回「原版藍」。
- **標題列**　選用「聖誕夜」時，圖示後方會飄起小雪，近處落得快，遠處落得慢。關閉動畫，雪點就會靜止喵　將滑鼠移到左上角的 JimmCL，標誌會向右滑動，展開為 **PCL-JimmCL**。五個入口平時只顯示圖示，滑鼠移過去就展開名稱，隱藏部分入口後其餘圖示仍會置中。進入伺服器管理等子頁，標題列會讓出位置給返回箭頭和頁面名稱。啟動時太長的版本名稱、步驟和速度會自動顯示省略號。

<a name="tools"></a>

## 這裡有個按鈕叫「千萬別點」

**更多 → 百寶箱** 裡的回聲洞收錄了 735 則原版留言。點一下，看它慢慢把話說完喵

![在百寶箱點選回聲洞，逐字顯示下一則原版留言](assets/screenshots/echo.gif)

- **今日人品、千萬別點**　前者每台電腦每天固定一個分數，後者嘛……按 Esc、再點一次或等幾秒就能恢復。
- **記憶體最佳化、清理遊戲垃圾**　記憶體整理效果因系統而異。清理時先列出記錄檔、當機報告、偵錯檔案和過期的暫存下載，確認後移到資源回收筒。不會清理存檔、模組、設定和螢幕截圖。
- **下載自訂檔案**　貼上 HTTP 或 HTTPS 連結，辨識檔名、選目錄，交給多執行緒下載工作處理。能看進度、取消和開啟資料夾。
- **啟動提示**　保留「你知道嗎」，還可以把自己的句子放進 `JimmCL/hints.txt`。

<a name="updates"></a>

## 想知道這次更新了什麼？

![獨立軟體更新頁，選擇來源、更新方式或查看更新記錄](assets/screenshots/updates.png)

到 **設定 → 軟體更新** 選擇智慧偵測、GitHub 或 GitCode。可以背景下載、結束程式後安裝，也能只提醒或關掉自動檢查。隨時可以手動檢查、查看更新記錄。下載後會核對檔案大小和 SHA-256，並保留舊版備份。更新前後都能看到改了什麼。更新程式會將 v1.3.001 識別為 v1.3.0 之後、v1.3.1 之前的修訂版。

獨立微軟應用測試版已停止維護，正式版沿用 v1.0.18 的微軟登入設定。更多細節見[功能說明](https://github.com/J1mmyGu0/JimmCL/blob/jimmcl-legacy/official-port/FEATURES.md)。

## 感謝

原作者 **龙腾猫跃** · [支持 PCL](https://meloong.com/afd/a/LTCat) · 協力開發者 **HerobrineXia**

感謝 MeloongCore、Terracotta（Burning_TNT）、EasyTier、BMCLAPI、MC 百科和所有貢獻者。J 圖示參考了 Patrick 的 PCL 六邊形圖示。保留原始署名和[授權條款](LICENCE)。JimmCL 由叶满径獨立維護，遇到問題請在這裡回報喵
