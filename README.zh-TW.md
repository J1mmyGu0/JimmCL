<p align="center"><img src="assets/jimmcl-logo.png" width="104" alt="JimmCL"></p>

<h1 align="center">PCL-JimmCL</h1>

<p align="center"><a href="README.md">English</a> · <a href="README.zh-CN.md">简体中文</a> · <a href="README.zh-TW.md">繁體中文</a></p>

<p align="center"><strong>把自己想用的小功能塞進 PCL，慢慢改成順手的樣子喵</strong></p>
<p align="center"><a href="https://github.com/J1mmyGu0/JimmCL/releases/latest">GitHub 下載</a>　·　<a href="https://gitcode.com/J1mmyGu0/JimmCL/releases">GitCode 下載</a>　·　<a href="https://github.com/J1mmyGu0/JimmCL/issues">回報問題</a></p>

JimmCL 是由 **叶满径** 以 **龙腾猫跃** 的 [Plain Craft Launcher](https://github.com/Meloong-Git/PCL) 為基礎，獨立維護的 Minecraft Java 版啟動器。**2.0 已將桌面介面移植到 Avalonia**，在 Windows 上可以繼續使用原有的遊戲資料夾、存檔和版本隔離設定。

想知道誰在玩、世界開放了沒？點上方的 **社交 → 網路**，就能看到大家正在玩的版本，也能把群聊獨立成一個視窗喵

![星空藍主題下的成員清單，正在玩 Fabric 26.3 的 Maple 右側有申請加入按鈕](assets/screenshots/avalonia/network.png)

> 圖片呈現目前原始碼在 Windows 上執行的介面。玩家、對話、資源清單和伺服器設定採用範例資料。**成員清單右側的加入按鈕、按 Enter 傳送和新的上線判斷仍在測試**，目前的正式版可能與圖片不同喵

## 一起玩，從一個群聊開始

**小藍盾負責連通電腦，JimmCL 負責群聊。** 大家先在 Radmin LAN 加入同一個私人網路，再由一個人在 JimmCL 建立群聊，取好群名後把群邀請碼私下傳給其他人。已經拿到邀請碼的朋友直接選「我有邀請碼」就好喵

- **看誰在線上**　藍色表示在線上，綠色表示正在玩遊戲，灰色表示離線。測試版收到對方 JimmCL 的有效狀態後才會點亮頭像。只開小藍盾不會觸發上線通知。
- **管理群聊**　可以建立多個群組，在「我的群聊」裡切換。每次只連線到目前的群組，切換群聊不影響小藍盾裡的網路。在成員上按右鍵即可置頂。暱稱與頭像只需設定一次，之後的變更會同步給線上成員。選擇「自動使用正版頭像」後，群組成員會收到你的公開遊戲名稱，用來查找皮膚。
- **私訊與群聊**　點頭像傳私訊，或點「群聊」找大家。訊息在成員間採用端對端加密，只會傳給線上的人，結束啟動器後清空。測試版按 Enter 傳送，貼上多行文字會合成一行。

| 獨立成員視窗 | 群聊 | 私訊與送達狀態 |
| :---: | :---: | :---: |
| ![置頂成員、遊戲中、線上與離線分組](assets/screenshots/avalonia/members.png) | ![樹屋小隊正在約定集合地點](assets/screenshots/avalonia/group.png) | ![和 Maple 確認遊戲版本](assets/screenshots/avalonia/chat.png) |

好友上線、開始遊戲、傳來邀請或訊息、進入你的世界時，螢幕右下角會顯示通知。想安靜玩一會兒，可以在「網路設定」關閉桌面通知。

<p align="center"><img src="assets/screenshots/avalonia/online.png" width="332" alt="上線與開始遊戲的桌面通知"> <img src="assets/screenshots/avalonia/message.png" width="332" alt="好友訊息預覽"></p>

## 什麼時候可以加入好友的世界？

綠色只表示對方正在玩遊戲。房主需要在「網路設定」分享遊戲版本、允許加入，再於單人世界按 Esc，選擇「開放至區域網路」。雙方使用新版時，JimmCL 會自動辨識世界的連接埠，透過小藍盾連線。

| 房主選擇加入權限 | 房主收到加入申請 |
| :---: | :---: |
| ![選擇頭像、分享遊戲版本和請求後加入](assets/screenshots/avalonia/profile.png) | ![在私訊中同意或拒絕申請](assets/screenshots/avalonia/approval.png) |

選「請求後加入」，好友點「申請加入」後要等房主同意。選「成員可直接加入」，好友點「加入遊戲」即可。關閉世界或選「不允許加入」，按鈕就會消失。請事先安裝相符的遊戲版本與載入器。加入權限只控制啟動器內的邀請與加入流程，請只在信任的網路上開放世界。

## 還有兩種連線方式

| [陶瓦連線](https://github.com/burningtnt/Terracotta) | Java 伺服器 |
| :---: | :---: |
| ![用房間碼建立或加入陶瓦房間](assets/screenshots/avalonia/rooms.png) | ![選擇 Paper、遊戲版本和連線方式](assets/screenshots/avalonia/server.png) |

**社交 → 連線** 可以用房間碼邀請好友一起玩單人存檔。**社交 → 伺服器** 可以建立和管理本機伺服器、安裝外掛，也能用自己的 Lolia 帳號設定公網映射。

## 為下一次冒險做準備

| 跨三個網站搜尋 Mod | 皮膚衣櫃 |
| :---: | :---: |
| ![同一清單裡的 Modrinth、CurseForge 和構築者範例專案](assets/screenshots/avalonia/mods.png) | ![在衣櫃預覽皮膚正反面](assets/screenshots/avalonia/wardrobe.png) |

- **資源與存檔**　一起搜尋 Modrinth、CurseForge 和構築者，依遊戲版本和載入器篩選。下載世界時選擇目標實例，地圖會裝進對應的存檔資料夾。
- **皮膚與披風**　逛逛 LittleSkin，把喜歡的皮膚放進衣櫃。登入正版帳號後，還能更換遊戲皮膚和已擁有的披風。
- **其他用戶端**　可以安裝多份 Horizon 實例、管理各自的 Mod，也能讀取和啟動 Lunar Client 裡建好的設定檔。Horizon 需要擁有遊戲的 Microsoft 帳號。

## 帶著原本的存檔，換個新介面

到「更多 → 資料移轉」預覽可匯入的舊設定與媒體。只匯入設定時，原資料夾會保留。移動遊戲資料夾需要另外勾選，帳號和登入權杖不會一起匯入。一般版和只支援 Microsoft 正版登入的 r 版分別更新。

| 啟動頁與版本選擇 | 匯入前預覽 |
| :---: | :---: |
| ![在一般版中選擇 Fabric 26.3](assets/screenshots/avalonia/home.png) | ![選擇舊版資料夾，視需要移動遊戲資料夾](assets/screenshots/avalonia/migration.png) |

| 星空藍與字型設定 | 更新來源與更新方式 |
| :---: | :---: |
| ![原版藍、星空藍和兩套字型設定](assets/screenshots/avalonia/theme.png) | ![選擇更新來源、查看更新紀錄](assets/screenshots/avalonia/updates.png) |

在[語言設定](assets/screenshots/avalonia/language.png)可選簡體中文、繁體中文和 English，地區格式可以單獨設定。想換換口味，試試「原版藍」，獨立好友視窗也會跟著變色喵

更新來源可選 GitHub、GitCode 或智慧偵測，也可以只接收更新通知。等下載的時候，還能到[百寶箱](assets/screenshots/avalonia/tools.png)讀讀回聲洞裡的原版留言喵

社交功能仍處於 Beta 階段。遇到問題時，歡迎到 [Issues](https://github.com/J1mmyGu0/JimmCL/issues) 留下版本號和重現步驟。貼圖前記得遮住邀請碼和帳號資訊喵

## 感謝

原作者 **龙腾猫跃** · [支持 PCL](https://meloong.com/afd/a/LTCat) · 協力開發者 **HerobrineXia**

感謝 MeloongCore、Terracotta（Burning_TNT）、EasyTier、BMCLAPI、MC 百科和所有貢獻者。J 圖示參考了 Patrick 的 PCL 六邊形圖示。保留原始署名和[授權條款](LICENCE)。JimmCL 由叶满径獨立維護，遇到問題請在這裡回報喵
