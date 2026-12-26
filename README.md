# Nine Sols - Battle Memories Extended

[English](#english) | [繁體中文](#繁體中文)

An unofficial mod for Nine Sols that turns **Battle Memories** into a practice mode for the whole game.

![Teleport map in Battle Memories with save points and a boss challenge](docs/teleport_map.png)

## English

### Features

Map
- In Battle Memories, the save point menu gets the regular teleport map, so every save point can be reached for practice.
- Battle Memories boss challenges are shown on the same map as gold icons. Picking one starts the boss fight and returns you to the start afterwards. The original boss challenge entry is hidden, since it is merged into the map.
- The Battle Memories doors of boss rooms are removed, so boss rooms can also be entered on foot.
- A few side areas without a save point, ones with a fight, get their own blue icons.
- Areas with a mini boss show the mini boss symbol in gold and the mini boss name; in areas with save points, the save point nearest the mini boss shows them.
- The added icons show the preview picture of the area they are in.
- The New Kunlun Central Hall gets an icon at its giant elevator; you walk out of the elevator.
- The map, inventory and encyclopedia tabs are available in Battle Memories, in the pause menu; the inventory and encyclopedia also in the save point menu. The encyclopedia has every entry unlocked. The map key opens the map directly.
- Yi holds the sky elevator pass and the Abandoned Mines pass, so their doors open.
- Switches that are still unused are used for you when you come near: interact panels, Nymph hack points, and rolled-up ropes. Breakable walls nearby are broken, and nearby locked lifts and story-locked exits open too. Many switches and walls work from one side only, so this lets routes be taken in both directions. Hack panels with a mini game are left for you to hack. It can be turned off with `Gameplay.AutoOpenDoors` in the config file.
- In the New Kunlun Cortex Center and the New Kunlun Central Hall, every door that is still shut opens when you come near, hack doors included.
- Turrets that guard one-way doors start shut down, so those routes can be taken in both directions too.

Story states
- The Four Seasons Pavilion is entered in its peaceful state from before the final battle; its tree works as a regular save point.
- The radio call in the New Kunlun Central Hall is skipped.
- The jump scare at the entrance of the New Kunlun Cortex Center is skipped; you start at the flower entrance.
- An extra icon labelled "Escape", next to the save point of the lab where Yi wakes up from Eigong's memory, starts the escape right after the wake-up scene. A death during the escape respawns there too.
- The HUD stays visible during the escape. The original game hides it there.

Yi boss
- A new boss challenge on the map, "羿" (Yi): fight a second Yi, controlled by the mod, in Eigong's arena. The arena's own intro plays first, with Yi standing in Eigong's place, two Celestial Enforcers behind him who leave before the fight; the music is either Eigong's third phase or the village battle, at random. It uses the player's own moves: sword combos, charged slashes, dashes, jumps and air attacks, parries, the talisman palm, the kick and potions. Beating it returns you to the hub.
- The lower its health, the more rhythm combos it mixes in.
- At high health it plays loosely and leaves openings; it tightens up as its health drops, and fights at full strength from half health, once its revive jade has been used, and once its potions are all drunk. At full strength it plays like a skilled player: a charge held while moving, the charged slash from range, roll and jump chains into the charged slash or the palm.
- A move the original Yi never had: at full strength, when you keep your distance and it does not need a potion, it makes hand signs and raises a shield like the monsters' shields (Jiequan's). While the shield is up, only shield-breaking attacks get through: the charged slash, the piercing arrow from level 2, and the Unbounded Counter. They break the shield and deal their normal damage; every other attack only clinks off it. A hit during the hand signs stops the shield, and it raises the shield again whenever it is safe. Its own parries and counters still work behind the shield.
- It wears jades as a player would: quicker sword combos, quicker potions, a counter that turns its internal injury into yours, and damage reflected by an accurate parry.
- The game's rules apply to both sides: the talisman palm and the first two arrows cannot be parried, a talisman explosion cannot be rolled away from (only interrupting the move that sets it off stops it), and a talisman explosion or the piercing arrow knocks the target down.
- Some jades show on it as they do on the player: the big sword's explosions, the chi blade, the shield and internal injury.
- It can be turned off with `YiBoss.Enabled` in the config file.

How Yi's fighting was tuned
- After his first release, over 40 more hours went into tuning and improving him, automated testing included. That is a large part of this mod's development time.
- His moves are based on the player character's real ones: they were recorded in the game, measured for timing, distance and reach, and then given to him.
- He usually reacts about 0.15 to 0.25 seconds after he sees what you do. Anything faster he has to anticipate.
- The tuning came from repeated fights: play, read the log to see why he was hit and which of his habits could be exploited, fix them, and play again.
- An automated player also fights him to find situations a person would rarely run into, and more than 100 scripted situations check that a change has not broken his other answers.
- He often has several answers to the same situation, so no single fixed routine should beat him every time.

Yi's state
- Every run starts from the game's built-in Battle Memories data, and nothing is saved, so no area is left changed by an earlier run.
- Your jades, talisman style and arrows are kept between runs.
- The talisman skill that destroys Tianhuo growths is always unlocked, so the late-game areas can be played.
- Returning to the hub undoes the story changes made in the areas you visited.

Safety
- A few areas that cannot work outside the story (some story memories and the giant elevator) send you back to the hub when you walk into them.
- If a cutscene gets stuck, the mod tries to restart it, and sends you back to the hub if that fails.
- Only active in Battle Memories. Regular saves and the Battle Memories save slot are never written.

### Install

1. Close the game.
2. Download the latest zip from [Releases](https://github.com/ifchen0/NineSolsBattleMemoriesExtended/releases) or [itch.io](https://ifchen0.itch.io/nine-sols-battle-memories-extended) and extract the whole zip anywhere (e.g. the desktop).
3. Double-click `Install.bat`. It finds the game folder in Steam and installs the mod; if it cannot, drag the game folder into the window when asked.
4. Start the game normally and choose Battle Memories from the main menu.

- If Windows shows "Windows protected your PC", click "More info" > "Run anyway".
- The zip includes BepInEx 5.4.23.6; no mod manager is needed. If BepInEx is already installed for other mods, the installer keeps it and its settings and only adds this mod.
- Manual install: copy everything inside the zip's `files` folder into the game folder (the one containing `NineSols.exe`). See `README.txt` in the zip.

### Uninstall

Double-click `Uninstall.bat`. If no other mod uses BepInEx, it asks whether to remove BepInEx too.

### Notes

- A game update may break the mod.
- This mod is not affiliated with or endorsed by Red Candle Games.

### License

All rights reserved. You may download and use this mod for personal play. Re-uploading, redistributing, selling, or publishing modified versions is not allowed without permission. Please share the link to this page or the [itch.io page](https://ifchen0.itch.io/nine-sols-battle-memories-extended) instead. See [LICENSE](LICENSE).

## 繁體中文

### 功能

地圖
- 「交戰回憶」模式中，存檔點選單會出現「神遊」，可以傳送到所有存檔點，用來練習任何區域。
- 交戰回憶的 boss 挑戰點合併到神遊地圖上，以金黃色圖示標示。選了就直接進入 boss 戰，打完回到起點。原本的「交戰」入口已併入神遊，所以會隱藏。
- 移除 boss 房的交戰回憶門，也可以走進 boss 房。
- 少數沒有存檔點、但有戰鬥的支線區域，地圖上另有藍色圖示可以直接進入。
- 有小 boss 的區域顯示金黃色小 boss 符號和小 boss 名字；有存檔點的區域則標在離小 boss 最近的存檔點上。
- 新增的圖示會顯示所在區域的預覽圖。
- 新崑崙中央大殿多一個巨型電梯的圖示，進入時從電梯走出來。
- 地圖、物品欄、圖鑑分頁在交戰回憶中也能使用（物品欄、圖鑑在存檔點選單也能開），圖鑑全部解開。按地圖鍵會直接顯示地圖。
- 易持有天梯通行牌與古礦坑通行令牌，對應的門都能打開。
- 靠近還沒啟動的機關時會自動啟動：互動面板、玄蝶駭入點，收起的繩子也會放下；附近可破壞的牆會被打破，附近上鎖的升降梯和因劇情關閉的出口也會打開。很多開關和牆只能從單側操作，這樣路線就能雙向走。需要玩小遊戲的駭入面板會留給你自己駭入。可在設定檔用 `Gameplay.AutoOpenDoors` 關閉。
- 新崑崙運算場和新崑崙中央大殿裡還關著的門，靠近時都會打開，駭入門也包括在內。
- 守著單向門的砲台一開始就是關閉的，這些路線也能雙向走。

劇情狀態
- 四季閣以最終決戰前的和平狀態進入，古樹可以當一般存檔點使用。
- 跳過新崑崙中央大殿的無線電通話。
- 跳過新崑崙運算場入口的驚嚇演出，直接從花入口開始。
- 羿從易公回憶中醒來的研究所存檔點旁邊，多一個「逃出研究所」圖示，從甦醒劇情之後直接開始逃出。逃出途中死掉也會在那裡重生。
- 逃出研究所途中 HUD 會保持顯示（原版遊戲在那段會隱藏 HUD）。

羿 boss 戰
- 地圖上多一個 boss 挑戰「羿」：在易公的 boss 房和 mod 操控的另一個羿對戰。先播 boss 房原本的開場，由羿站在易公的位置；音樂隨機為易公第三階段或村莊戰鬥的曲子。對手使用和玩家相同的招式：劍招連段、蓄力斬、衝刺、跳躍與空中攻擊、格擋、貼符、踢擊和喝藥。打贏後回到起點。
- 對手的血量越低，會混入越多節奏型連招。
- 對手血量高時打法較鬆、會露出破綻；血量越低越認真，血量一半以下、用掉復活玉或藥喝完後就以全力應戰。全力時打法接近熟練的玩家：邊移動邊保留蓄力、遠距離用蓄力斬、翻滾和跳躍連接蓄力斬或貼符。
- 原版羿沒有的招式：全力時，如果玩家保持距離、對手又不需要喝藥，會結手印張開像怪物那樣的護盾（參考截全）。護盾在時只有破盾攻擊有效：蓄力斬、2 級以上的穿雲箭、無量反擊，打中會破盾並造成原本的傷害；其他攻擊只會發出「咖」的一聲。結手印途中被打中就張不開；只要安全就會再張開。護盾在時，對手照樣能格擋和反擊。
- 對手像玩家一樣裝備玉石：連斬更快、喝藥更快、無量反擊時把自己的內傷轉給玩家、精準格擋時反彈傷害。
- 雙方都遵守遊戲規則：貼符和前兩種箭無法格擋；符咒引爆無法用翻滾躲開，只能打斷對方的引爆動作；被符咒引爆或穿雲箭打中會倒地。
- 部分玉石效果會像在玩家身上一樣顯示在對手身上：爆劍的爆炸、劍氣、護盾和內傷。
- 可在設定檔用 `YiBoss.Enabled` 關閉。

羿的打法是怎麼調出來的
- 羿第一次發布之後，又花了 40 小時以上調整和改進，包含自動測試的時間。這是這個 mod 開發時間的很大一部分。
- 招式以玩家角色在遊戲中的實際動作為準：錄下動作，量出每一招的時間、距離和攻擊範圍，再讓羿照著做。
- 羿看到玩家的動作後，大多要隔約 0.15 至 0.25 秒才會反應，更快的攻擊只能靠預判。
- 調整靠的是反覆對戰：實際打過後從紀錄找出羿為什麼被打中、哪些習慣會被玩家抓來利用，修正後再打。
- 另外用自動操作的玩家和羿對打，找出人不容易試到的狀況；還有 100 多個固定情境，用來檢查修改有沒有弄壞原本的應對。
- 同一種情況常有幾種應對，避免只靠一套固定打法就能贏。

羿的狀態
- 每次都從遊戲內建的交戰回憶資料開始，也不會存檔，所以不會留下前一次遊玩造成的變化。
- 玉石、符咒流派、弓箭的組合會沿用上一次的設定。
- 一律開啟摧毀天禍肉塊的符咒能力，後期區域才能正常推進。
- 回到起點（hub）時，會還原在各區域造成的劇情變化。

安全機制
- 少數在劇情外無法正常運作的區域（部分劇情回憶、巨型電梯），走進去時會直接送回起點。
- 劇情動畫卡住時，會嘗試重新播放；還是不行就送回起點。
- 只在交戰回憶模式生效，不會寫入一般存檔，也不會寫入交戰回憶的存檔欄位。

### 安裝

1. 先關閉遊戲。
2. 從 [Releases](https://github.com/ifchen0/NineSolsBattleMemoriesExtended/releases) 或 [itch.io](https://ifchen0.itch.io/nine-sols-battle-memories-extended) 下載最新的 zip，把整個 zip 解壓縮到任意位置（例如桌面）。
3. 雙擊 `Install.bat`。會自動找到 Steam 裡的遊戲資料夾並安裝；找不到時，照畫面指示把遊戲資料夾拖進視窗即可。
4. 正常啟動遊戲，從主選單進入「交戰回憶」。

- 如果 Windows 跳出「Windows 已保護您的電腦」，按「其他資訊」>「仍要執行」。
- zip 已內含 BepInEx 5.4.23.6，不需要 mod 管理器。已經用 BepInEx 裝了其他 mod 的話，安裝程式會保留原本的設定，只加入這個 mod。
- 手動安裝：把 zip 裡 `files` 資料夾「裡面」的所有東西複製到遊戲資料夾（有 `NineSols.exe` 的那一層）。詳見 zip 裡的 `README.txt`。

### 移除

雙擊 `Uninstall.bat`。如果沒有其他 mod 在用 BepInEx，會問你要不要一起移除。

### 注意

- 遊戲更新後 mod 可能失效。
- 這是非官方 mod，與赤燭遊戲（Red Candle Games）無關。

### 授權

保留所有權利。可以下載並在個人遊玩中使用；未經同意，禁止重新上傳、轉載、販售，或發布修改版本。想分享請貼這個頁面或 [itch.io 頁面](https://ifchen0.itch.io/nine-sols-battle-memories-extended) 的連結。詳見 [LICENSE](LICENSE)。
