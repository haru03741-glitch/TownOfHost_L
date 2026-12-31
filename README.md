# TownOfHost-L

## TownOfHost-Lへようこそ！
このMODはTOH-hamoのフォークです！(TOH-Y のコードも元になっています)
### よくある質問
- 公開ルームは使えるの？
  - 使えます。公式サーバーでは TOH_L の部屋に Mod の部屋であることを示す印 (Mod GUID) を付けて立てます。
  - TOH_L を入れた人が「ゲームを探す」で部屋を探すと、初期設定では TOH_L の部屋だけが表示されます。クライアント設定の「TOH_Lの部屋だけ表示」を切ると、ほかのモッド部屋も探せます。
  - バニラ（モッドなし）のプレイヤーも部屋コードで TOH_L の部屋に入れます。

- 役職の説明はどこを見ればいい？
  - ゲーム内の役職辞典や、チャットのヘルプコマンド (`/h` `/help`) をご覧ください。
  - 自身の役職説明が一番初めの会議にチャットで表示される設定もあります。

- マッドの道連れないの？
  - 入れるマッドを選んでから、バフ属性を付与する>>リベンジャーの選択で道連れマッドを作成できます。それ以外にもたくさんの属性を付与することで様々な能力をもたせることが可能です。

- ホスト以外も Mod を入れていい？
  - 入れても遊べます。TOH_L はホストだけが入れれば動く Mod なので、参加する人が入れる必要はありません。
  - ホストが同じバージョンの TOH_L なら、参加した人の画面にも TOH_L の表示が出ます。出るのは、ロビーの設定の一覧、イントロの役職と陣営、タスクの欄の役職の説明、キル・能力・ペットのボタンの字 (使えない時はボタンを隠します)、ボタンの隅の能力の残り回数、結果画面の全員の役職の一覧です。
  - この時、参加した人のゲームでエラーが起きると、不具合を調べられるように、エラーの内容と起きた場所がホストのログに残ります。フレンドコードやパソコンのフォルダの名前は伏せて送ります。送りたくない時は BepInEx の設定ファイルの `Send Errors To Host` を `false` にしてください。
  - ホストの TOH_L と自分の TOH_L のバージョンが違う時や、バニラ部屋（モッドなし）やほかの Mod を入れたホストの部屋では、TOH_L の機能は止まり、バニラのプレイヤーとして遊べます。つまり、TOH_L を入れたままでもほかの Mod の部屋に参加はできます。
  - 部屋を抜けて自分で部屋を立てると、TOH_L のホストに戻ります。参加中の部屋でホストを引き継いだ場合は、その部屋では本編のホストのままです。

- ほかの Mod と一緒に入れられる？
  - 現在、本家TOH・TOH_Y・TOH-hamo を含め、ほかの Mod と同じ Among Us に一緒に入れることはできません。TOH_L だけを入れてください。

- ペットの問題は？
  - ペットを撫でて能力を使う役職があるため、試合中は生きている全員にペットが付きます (ペットを付けていない人には仮のペットが付きます)。どの役職でも同じように付くので、ペットの有無で役職は分かりません。
  - 死亡した方のペットは外れ、生存者には見えなくなります。現在のバニラの仕様とは異なりますのでご注意ください。

- TOH_Yとなにがちがうの？
  - TOH_Y の役職と機能を元に、作りを大きく組み直しています。ホストの操作盤・役職辞典・チャットの便利機能・配信向けの機能 (観客席・コメントの板・視聴者の干渉) などを足しています。
  - TOH_Y と同じ名前の役職・機能でも、挙動が変わっている所があります。

## ★見どころ: 通常の試合にかくれんぼの鬼と懐中電灯
- 役職「バーサーカー」: 通常モードの試合の途中で、インポスターが本編のかくれんぼの鬼の姿 (マスク姿) に変わります。Mod を入れていない参加者の画面にも鬼の姿で映ります。
- 懐中電灯モード・属性「ライティング」: 通常モードの試合で、かくれんぼの懐中電灯の視界を出します。こちらも Mod を入れていない参加者の画面で動きます。
- どちらも、ホストだけが TOH_L を入れていれば動きます。

## ★翻訳 / Translation

訳は [Resources/Lang](Resources/Lang) に、言語ごとのファイル (`ja_JP.jsonc` など) で入っています。直した訳は Discord へファイルを送るか、Pull Request でお寄せください。

1. [tools/lang-editor.html](tools/lang-editor.html) をダウンロードしてブラウザで開き、「GitHub の最新から」を押す。日本語と英語を見ながら訳せます。未訳の行だけの表示と、`{0}` やタグの抜けの確認も付いています。
2. 「保存」でできた `言語.jsonc` を、Among Us のフォルダの `Language` に入れる。ゲームを動かしたままでも、保存するたびに反映されます。書き間違いがあれば行番号が出ます。
3. ゲームの中では、F5+T で読み直し、F5+X で今の言語の訳 (`export_言語.jsonc`) と未訳の一覧 (`todo_言語.jsonc`) を `Language` に書き出せます。

Translations live in [Resources/Lang](Resources/Lang), one file per language. Download [tools/lang-editor.html](tools/lang-editor.html), open it in your browser, press "Load from GitHub" and translate. Put the saved file into the `Language` folder next to Among Us.exe to try it at once, then send it to us on Discord or open a pull request. New languages need no code changes.

## ★この Mod について

この Mod は非公式のものであり、この Mod の開発に関して Among Us の開発元である"Innersloth"は一切関与していません。<br>
この Mod の問題などに関して公式に問い合わせないでください。<br>

この Mod は、[TownOfHost](https://github.com/tukasa0001/TownOfHost) を元にした [TownOfHost_Y](https://github.com/Yumenopai/TownOfHost_Y) を改変したものです。2026年11月から、haru・waffle ほか TownOfHost-L の開発者が改変しています。ライセンスは元と同じ GPL-3.0 です ([LICENSE](LICENSE))。<br>
役職アニメーションパックの絵の一部には [Twemoji](https://github.com/jdecked/twemoji) ([CC-BY 4.0](https://creativecommons.org/licenses/by/4.0/)) を使っています。<br>

本家TOH、TOH_Yと別の開発者が作成しているので、この Mod の問題などに関して本家TOH、TOH_Yの方に問い合わせないでください。<br>

基本、このMODのバグ報告や質問などは[Discord](https://discord.gg/Bv8XRBvCXW)でのみ対応しております。<br>

### English
This Readme is basically for Japanese only, and you may not be able to read it even though you came to this, sorry.<br>

We also use a translator for all in-game translations into English. If there is something wrong, please write in discord with the changed words and sentences and we may be able to help.<br>

TownOfHost-L is a host-only mod: only the host needs to install it. Players who have TownOfHost-L installed can also join other rooms. If the host runs the same version of TownOfHost-L, they see the lobby settings list, their role in the intro and the task list, and every player's role on the results screen. In any other room, the mod's features are turned off and they play as normal players. Public lobbies are supported.<br>

TownOfHost-L is a modified version of [TownOfHost_Y](https://github.com/Yumenopai/TownOfHost_Y), which is itself based on [TownOfHost](https://github.com/tukasa0001/TownOfHost). It has been modified by haru, waffle and other TownOfHost-L contributors since November 2026, and is licensed under GPL-3.0, the same as the original ([LICENSE](LICENSE)).<br>

Highlight: TownOfHost-L brings the Hide and Seek Seeker (the Berserker role) and the Hide and Seek flashlight (Flashlight Mode and the Lighting add-on) into normal-mode games, and players without the mod see them too. Only the host needs the mod.<br>

Thank you for finding and using TOH_L!<br>

## ★リリース
**最新バージョンは[こちらからダウンロード](https://github.com/haru03741-glitch/TownOfHost_L/releases/latest)**<br>

**Android (スマホ)**: [v2.1.0 のページ](https://github.com/haru03741-glitch/TownOfHost_L/releases/tag/v2.1.0)にある `OpenHostGo-v0.2.1.apk` を入れてアプリを開き、「Town Of Host L」を選んでダウンロードしてください。新しいバージョンが出ると、アプリを開いた時に自動で入れ替わります。公式サーバーでホストするには、アプリの「Google」の欄からログインしてください。アカウントを選んで Among Us のアカウント管理のページが出たら、ページの上の帯の「←」(ランチャーに戻る) を押すとログインが済みます。<br>

※[TownOfHost](https://github.com/tukasa0001/TownOfHost) Fork<br>
※[TownOfHost_Y](https://github.com/Yumenopai/TownOfHost_Y) Fork<br>
※[TownOfHost_hamo](https://github.com/rar006/TownOfHost-hamo) Fork<br>

## ★送信する情報とプライバシー
**最終更新: 2026-12-28**

TOH_L が端末の外へ送る情報と、その使い道です。広告や利用状況の分析 (アナリティクス) の仕組みは入っていません。TOH_L はホストだけが入れる Mod なので、ホストが送る物には、部屋に参加した人 (Mod を入れていない人も含む) の情報が入る物があります。

### 1. いつも送る物

| いつ | 送り先 | 送る情報 | 使い道 |
| :--- | :--- | :--- | :--- |
| ホストをした試合の終わり (廃村を除く) | 運営のサーバー (`srv.nkzk.win`) | ホストのフレンドコード・モード・マップ・バージョン・勝った陣営・各役職の勝ち負け・キル数・死んだか・参加者のフレンドコードから作った値 (ハッシュ) | 役職の勝率の集計と、サイトのアカウントに結んだ人の戦績 |
| 同上 | 同上 | 試合のリプレイ: 参加者全員の表示名・色・役職・0.25 秒ごとの位置・キル・通報・投票・会議のチャット (コマンドを除き 1 件 120 字まで) | サイトのアカウントに結んだ人が見るリプレイ |
| 起動中 (3〜5 分ごと) | 運営のサーバー | 問い合わせだけ (情報は送りません) | 運営のお知らせと、BAN の対象の一覧の受け取り |
| ホストで部屋に入った時・人が入った時 | 運営のサーバー | 問い合わせだけ | ウェルカムメッセージの文の受け取り |
| ロビーにいる間 (1 分ごと) | 運営のサーバー | 問い合わせだけ | 二つ名の一覧の受け取り (部屋の人との照らし合わせは手元で行います) |
| 起動中 (3〜5 分ごと。ホストでロビーにいる間は 1 分ごと) | 運営のサーバー | 問い合わせだけ | アドオンとパックの一覧の受け取り。入れているパックに新しい物があれば、そのファイルも受け取ります |
| 起動した時 | GitHub | 問い合わせだけ | 更新とお知らせの確認、同梱のファイルの入れ直し |

リプレイはサイトのアカウントに結んだ人が試合に 1 人もいなければサーバーで捨て、残した物も結んだ参加者にだけ見せ、30 日で消します。運営のサーバーとの通信ではサーバーに接続元の IP アドレスが届きます。同じ PC からの送信だと分かるように、どの送信にも PC ごとの鍵から作った値を付けます。

### 2. 使った時だけ送る物

| 使う物 | 送り先 | 送る情報 |
| :--- | :--- | :--- |
| 不具合の報告・要望 (報告の画面・`/bug`・`/report`・`/req`) | 運営のサーバー → 運営の Discord | 報告した人の表示名とフレンドコード・ホストの表示名とフレンドコード・本文・選んだ画像や動画・状況 (マップ・役職など)・バージョン・Steam か Epic か・言語。不具合の報告にはホストのログ (下の注意) |
| 荒らしの通報 (`/rp`) | 同上 | 通報した人の表示名とフレンドコード・相手の表示名とフレンドコード・理由・相手の直近 10 件のチャット (時刻つき)。相手には知らせません |
| 二つ名・アンケート・役職の投票・サイトとの連携 (`/title`・`/survey`・`/rolepoll`・`/link`) | 運営のサーバー | 使った人のフレンドコード・ホストのフレンドコードと鍵の値・選んだ物。アンケートでは表示名と自由記述の答え。二つ名の交換では相手のフレンドコード |
| アドオン・パックを入れた時、♥ を押した時 | 運営のサーバー | 使った人のフレンドコードと鍵の値・アドオンやパックの ID・入れたか ♥ を付け外ししたか。入れた数と ♥ の数の集計に使います |
| VC ボットとの連携 (`/vc <コード>`) | 運営の VC ボット (`vc.nkzk.win`) | 部屋のコード・マップ・参加者全員の表示名・色・フレンドコード・生死・部屋と位置、試合の終わりに役職と結果 |
| Discord の Webhook (`/webhook <URL>`) | ホストが指定した Discord | 試合の結果 (全員の名前・役職・結果・1 枚にまとめた画像) と試合のログ・不具合の報告 |
| YouTube のチャットの読み込み (`/yt`) | YouTube | 配信のチャットを読むだけで、ゲームの情報は送りません |

Mod を入れていない人の二つ名・アンケートなどのコマンドは、ホストの TOH_L が代わりに送ります。

**ログについての注意**: 報告に付けるログは PC の利用者名・フレンドコード・PUID を伏せて送ります。部屋にいた人の名前とチャットはそのまま残ります。参加した人が `/bug` で送った報告にホストのログを付けるかは、設定画面の「TOH_Lの設定」にある「プレイヤーの報告に自分のログを付ける」で決めます (既定は ON)。ホスト自身の不具合の報告にはいつもログを付けます。

### 3. 部屋に参加した人へのお知らせ
ホストの設定「ウェルカムメッセージを出す時」が OFF でなければ、部屋に入った人へ、TOH_L がフレンドコードを運営のサーバーへ送ることがある旨をチャットで知らせます。ホストには初めて起動した時にリプレイとログの送信を知らせます。

### 4. 止め方
| 止めたい物 | 止め方 |
| :--- | :--- |
| 参加した人の報告にホストのログを付ける | 設定画面の「プレイヤーの報告に自分のログを付ける」を OFF |
| Discord の Webhook | `BepInEx/config` の TOH_L の設定ファイルで `[Other]` の `WebhookURL` を `none` に戻す |
| VC ボットとの連携 | `/vc off` (止めるまで次の起動以降も送り続けます) |
| 同梱のファイルの入れ直し | 設定ファイルの `[Client Options]` の `Package Sync` を `false` |
| 参加した側のエラーをホストへ送る | 設定ファイルの `[Client Options]` の `Send Errors To Host` を `false` |
| 二つ名・アンケート・報告など | 使わなければ送りません |

試合の終わりの戦績とリプレイの送信、お知らせ・BAN の対象の一覧・更新の確認には、止める設定はありません。

### 5. 端末の中に残す物
次の物はゲームのフォルダの `TOHL_DATA` と、`AppData\LocalLow\Innersloth\Among Us\TownOfHost_L` に保存し、報告に付けるログ以外は外へ送りません。
- ログ (チャットを含む・合計 300 MB を超えると古い物から消します)
- ホストの部屋で遊んだ人ごとの戦績 (フレンドコードごとに名前・試合数・勝ち・キルなど。`/me` で見る物)
- BAN の一覧・モデレーターの一覧・キックや BAN の記録 (フレンドコードと名前)
- 送った報告と、受けた報告の控え
- 配信の機能の視聴者のポイント (YouTube のチャンネル ID と名前)

### 6. 消してほしい時・問い合わせ
運営のサーバーに残った自分の情報を消してほしい時や、この節についての質問は、[Discord](https://discord.gg/Bv8XRBvCXW) へお寄せください。この節を変えた時は、この README とリリースノートでお知らせします。

## TOH_L外部サイト
[Discord](https://discord.gg/Bv8XRBvCXW)

## 開発者
- haru・waffle ほか TownOfHost-L の開発者
- TownOfHostの開発者様は省略。
- TownOfHost_Yの開発者様は省略。

## 移植・参考クレジット
役職の説明の最後に出る「From」は、その役職の出どころを、移した元の Mod の表示 (From やクレジット) に従って書いた物です。どの Mod が最初に考えたかを TOH_L が確かめた物ではありません。<br>
下の一覧では、TOH_L に入っているコードや仕組みを元の Mod ごとに並べています。別の Mod を通して持ってきた物は「〜経由」と添え、アイデアだけを借りた物は「〜のアイデア」と書いています。TownOfHost-hamo から移した役職は hamo の欄にまとめ、From に出る Mod ごとに分けています。<br>

- [本家TOH](https://github.com/tukasa0001/TownOfHost)・[TOH_H](https://github.com/Hyz-sui/TownOfHost-H)・[TOH_Y](https://github.com/Yumenopai/TownOfHost_Y)
  - Fork元であり、様々な機能の参考にしています。
- [TownOfPlus](https://github.com/tugaru1975/TownOfPlus)
  - MODクライアント視点霊界での視界ズーム
- [SuperNewRoles](https://github.com/ykundesu/SuperNewRoles)
  - オーバーキラー・自宅警備員・三匹の仔豚 (三匹の仔豚は TownOfHost-hamo 経由)
  - ジェミニの立ち止まりの判定 (マグロ・End K not 経由)
  - 人形使いのアイデア (リモコン)
  - 猫又系役職の道連れ・純愛者・神・自爆魔・マッドジェスター/マッドてるてる・パン屋レアコメント・にじいろスター/スター・ロビーBGMのミュート・波動砲・公式サーバーへの Mod GUID の登録 (オンラインの時だけ付け、ローカルの部屋では外す)・バスカーのアイデア
- [TheOtherRoles](https://github.com/TheOtherRolesAU/TheOtherRoles)
  - サングラス・弁護士・VIP・タイブレーカー・ゲッサー・チェインシフター・マフィア・ジャッカルサイドキック
  - バウンティハンター・ヴァンパイア・魔女・ベイト・メイヤー・シェリフ・スニッチ・ライター・シーア・ジャッカルのアイデア、Mod の作り方
- [The Other Roles: GM Edition](https://github.com/yukinogatari/TheOtherRoles-GM)
  - オポチュニスト・ウォッチャーのアイデア
- The Other Roles: GM Haoming Edition (haoming37)
  - シュレディンガーの猫・イビルトラッカーのアイデア
- [Nebula on the Ship](https://github.com/Dolly1016/Nebula)
  - タイトル画面から見れるInfoアナウンス画面
  - ドクター・スナイパー・バーサーカーのアイデア
  - incremental GC を実行時に切る方法 ([Nebula-Public](https://github.com/Dolly1016/Nebula-Public))
  - 設定画面の部品 (本編の絵で組む窓・スクロールする欄・ボタン) と、役職のカードの一覧と役職ごとの頁の設定画面 ([Nebula-Public](https://github.com/Dolly1016/Nebula-Public)・More Roles Plus 経由)
  - 設定画面の、板の下の操作の案内・カードに合わせると絵が滑り込む見出し・出る役職を縁の色で示すカードの考え方
- [Foolers Mod](https://github.com/MengTube/Foolers-Mod)
  - テロリスト
- [Town-Of-Us-R](https://github.com/eDonnes124/Town-Of-Us-R)
  - 恋人
- [au.libhalt.net](https://au.libhalt.net)
  - ジェスター・マッドメイトのアイデア
- [TownOfHostEdited](https://github.com/KARPED1EM/TownOfHostEdited)
  - スカベンジャー
  - 試合中にプレイヤーから届く不正な通信のチート対策
- [ExtremeRoles](https://github.com/yukieiji/ExtremeRoles)
  - トトカルチョ
  - ヤンデレのアイデア
  - hamo から移した役職 (下の TownOfHost-hamo の欄)
- [End K not](https://github.com/waffle-ful/Aeterna-End-K-not)
  - イビルバスカー・ジャッカルバスカー
  - ジェミニ
  - 本人の画面だけファントムの役職で、プレイヤーが押した消えるボタンをホストの判定へ回す処理
  - 切断された時に部屋を自動で作り直す流れ
  - 配信の視聴者がコメントで試合に干渉する仕組み (ポイント・待ち行列・干渉の種類)
  - YouTube ライブのコメントの読み取り
  - Among Us の外で動く番犬 (落ちた・固まった時に起動し直す) と、部屋を作り直せない時のプロセスごとの再起動
  - 終わったコルーチンが持っていた参照の解放
  - 起動時のパッチ当てで作る delegate 型の使い回し
  - Il2CppInterop.Runtime を write barrier 経由に書き換える手順と、それに合わせた incremental GC の切り替え
  - 偽の PlayerControl (CNO) の PlayerId を 200〜253 で回して使う形
  - 起動の待ちを減らす BepInEx のパッチャー
  - DLL だけを入れた環境の BepInEx 一式を、配布物と同じ物に揃える仕組み
  - Il2CppObjectBase.Pointer を覚える Il2CppInterop の書き換え
  - Unity のアロケータの設定と、Doorstop からそれを読ませる形
  - 起動直後のメニューでアカウント表示を止め、ログインを待たずにメニューを使えるようにする方法 (More Roles Plus 経由)
  - 設定の検索の一致判定 (More Roles Plus 経由)
  - ホストからインフルエンサーの絵札を 1 人の画面に出す方法
  - 波動砲のためとビームを偽の PlayerControl の名前で描く方法
  - 通常モードの試合で、Mod を入れていない参加者にもかくれんぼの鬼の体と懐中電灯を出す仕組み
- [Project Lotus](https://github.com/Lotus-AU/LotusContinued)
  - ジェミニ (自分そっくりの偽のプレイヤーを置く Duplicator の案)
- [Endless Host Roles](https://github.com/Gurge44/EndlessHostRoles)
  - バスカー (一時的に幽霊になって戻る仕組み・戻る時にマップの外かどうかを見る判定)
  - 配布物に入れる Unity Doorstop
  - 他のプレイヤーの外見を、PlayerInfo の送信と本人への変身解除で着せ替える方式
  - 会議の後の暗転を防ぐため、生存クルーが足りない時に死者を見た目だけ生き返らせる方法
  - 名前で絵を描く偽の PlayerControl (CustomNetObject) と、それを公式サーバーで通す形 (空の spawn・開始と会議明けの待ち)
  - ポータルメーカー (印の絵も)
  - 設定画面にタブを足す作り (More Roles Plus 経由)
  - 設定画面の検索欄 (本編のチャット入力欄を複製して使う作り)
  - タスクの種類ごとの無効化の分類 (ショート・コモン・ロング・その他)
  - ロビーの名前に付ける、別のフォントの開発者のタグ
  - チャットの荒らし対策 (禁止語・開始の催促)・耳打ち
  - チャットのコマンドの補完と貼り付け
  - 見せたくない書き込みを大きな空白で押し出し、会話を送り直す方法
  - 結果画面から自動でロビーへ戻る秒読み
  - 放置の警告の猶予・結果の選択・足止め中の人を除く条件
  - スマホのプレイヤーのキック
  - ホストの操作盤 (浮かせた窓に操作を並べる形)
  - モデレーター (Moderators.txt) にコマンドの一部を渡す仕組み
  - 設定を名前で変えるコマンド・ロビーの投票コマンド
  - 決めた時間だけプレイヤーのチャットを止めるミュート
  - 追放の画面の間の書き込みを、試合に戻ってから押し出す処理
  - 会議中の陣営チャット (インポスター・恋人)
  - 反転スケルドをロビーでは MapId 0 で持ち、試合を始める時に切り替える方式のアイデア
  - 追放の画面に陣営・役職・残りのキル役の数を出す仕組み
- [More Roles Plus](https://github.com/haru03741-glitch/More-Roles-Plus)
  - ロビーで本編のモード (通常 / かくれんぼ) を、GameManager を出し直して切り替える手順
  - 設定画面の検索欄と検索の結果のタブ、左の列の区分の字の作り
  - 設定画面の作り (設定の編集の部品・頁と目次・役職の一覧と役職ごとの頁・本編の設定の頁・スクロールする欄や入力欄などの部品)
  - 名前を付けた設定の保存と設定のコード (プリセットの頁・プリセットのファイル・受け渡しのフォルダ)
  - チャットの入力欄の拡張 (全部の文字・補完・貼り付け・前の文の呼び戻し)・耳打ち・チャットの荒らし対策
  - 自分の画面だけに出す返事を、チャット欄が出るまで溜めてから足す処理
  - 会議中の陣営チャット
  - 起動直後のメニューでアカウント表示を止める処理と、ログインの途中でメニューを離れた時の続き
  - 「ゲームを探す」画面で Mod GUID を付ける処理と、中身の無い mod の検索条件を外す処理 (SuperNewRoles の Mod GUID の登録を More Roles Plus が広げた物)
  - Android 版で、ランチャーが受け取ったトークンで Epic にログインする処理と、広告の初期化を止める処理 (More Roles Plus 経由)
  - Android 版で、ランチャーが受け取った Google のトークンで Epic にログインする処理と、広告の初期化を止める処理
- [AndroidUtilities / AuthFix](https://github.com/All-Of-Us-Mods/AndroidUtilities)
  - Android 版で、ランチャーから渡したトークンを使って Epic にログインする方法と、広告の初期化を止める方法のアイデア (End K not・More Roles Plus 経由)
- [Town of Host: Enhanced](https://github.com/EnhancedNetwork/TownofHost-Enhanced)
  - 設定画面の検索欄 (Drakos のコードを Endless Host Roles と More Roles Plus 経由で参照)
  - 追放の画面に役職を出す表示 (Endless Host Roles 経由)
- [TownOfHost-TheOtherRoles](https://github.com/music-discussion/TownOfHost-TheOtherRoles)
  - 追放の画面に陣営・役職を出す仕組み (追放者の名前に文を入れ、本編の文を見えなくする方式・Endless Host Roles 経由)
- [MoreGamemodes](https://github.com/Rabek009/MoreGamemodes)
  - 退出ペナルティで部屋を立てられなくなるのを防ぐ処理
  - 名前で絵を描く偽の PlayerControl (CustomNetObject)
  - チャットを大きな空白で押し出す処理
- [TownOfHost-Pko](https://github.com/satokazoku/TownOfHost-Pko)
  - ドラキュラ・サイレントキラー・迷者 (英雄・罪人・弔人)
- [TownOfHost-hamo](https://github.com/rar006/TownOfHost-hamo)
  - 属性: 天邪鬼・アムネシア・コネクティング・イレクター・徒党・ラストニュートラル・マジックハンド・ムーン・ニュース・ノットヴォウター・一匹狼・オープナー・パワフル・シリアル・スラッカー・スロースターター・スピーディング・スタック・トランスパレント・ウォーター・ジャンボ・シーラー・セキュアラー・シルバーブザー・スタミナー・インヘリタンス・ラストクルーメイト・レポーティング・サレンダー・シンボル・タフガイ・共存症・マーダー・ベトレイゲッサー・バーサーカー・サバイビング・ノーティス・アブソーブ・双子・三つ子・レッドラバーズ・イエローラバーズ・ブルーラバーズ・グリーンラバーズ・ホワイトラバーズ・パープルラバーズ・片思い・ダムド・アンチテレポーター
  - 幽霊役職: アシスティングエンジェル・デーモンクラッシャー・デーモンサポーター・デーモントラッカー・デーモンベンター・ゴーストノイズセンダー・ゴーストリセッター・ゴーストルーモア・ゴーストボタナー・ゴーストフラッドライター・ゴーストサボタージュ・守護天使・インフルエンサー
  - hamo から移した役職 (役職の From ごと):
    - TownOfHost-hamo: 守護者・ナイスハッカー・リピーター・イビルコマンダー・フレーマー・マエストロ・サロゲート・マッドカイザー・アンチヒーロー・マッドマジック・ミューター・ヌル・アライグマ・バウンティゲッサー (属性)・アブダクター・アルカナ・ヴィラン(インポスター)・アステル・バットガール・ビギナーインポスター・ブラックマッドメイト・ブラックビジョナー・カタリスト・クロックワーカー・コンダクター・コネクター・コレクシス・ダオシー・ダークシェリフ・エクスペリンサー・フェイクジェスター・カレイ・ヒュージティブ・ハトホルとセクメト・インフェクト・インフェクデッド・密告者・ジュリエット・レジェンドスター・ライフセーバー・孤独な狼・ルパン・マッドカウント・マッドインビジブル・マッドカインド・マッドパラサイト・マッドサイコ・マッドスクリーム・マッドセンダー・記憶復元者・マーメイド・メッセンジャー・ノーチラス・パリティ・ファラオ・大統領・プロフェッショナル・リザルター・リバーサル・ロミオ・センダー・スリーパー・サーマウント・トゥモロー・トラウマ・タイプライター・織姫・悪役の狼
    - [TownOfHost-K](https://github.com/KYMario/TownOfHost-K): アナライザー・ナイスアドナー・ウルトラスター・アンチレポーター・バルーナー・爆弾魔・イビルアドナー・イビルブレンダー・大狼・マッドアベンジャー・ジャッカルウルフ・リミッター・マッドチェンジャー・君臨者・マッドワーカー・エイリアン・ハイジャックエイリアン・オールラウンダー・彦星・かけだし占い師・記憶喪失者・アンドロイド・アーチャー・バケネコ・バンカー・ボーダーキラー・ケーキ屋・シェフ・カムバッカー・コネクトセーバー・カウントキラー・カースメーカー・カーサー・デクレッシェンド・ドッペルゲンガー・ドライバー・一途な狼・エフィシェンシー・空虚者・イビルメーカー・イビルサテライト・イビルテラー・フォーチュナー・妖狐・ギャスプ・死神・ガードマスター・捜査官・ジャッカルエイリアン・ジャッカルマフィア・ジャッカルドール・ジャンパー・マッドベイト・マッドベトレイヤー・マッドハッカー・マッドリデュース・マッドテラー・マッドトラッカー・マッドウェア・マドンナ・ミッショナー・モグラ・モノクラー・ナイスロガー・ノーティファー・鵺・観察者・怪盗・ぽんこつ占い師・プログレスキラー・クイックキラー・リモートキラー・サンタクロース・サテライト・巫女・雪だるま・ストルナー・藁人形・タスクスター・テレポートキラー・裏切者・アンフォーチュナー・ベントハンター・ベントマスター・ベントオープナー・ウォーカー・ホワイトハッカー・狼少年・ブラッドラスト・イビルボタナー・スピードスター・プロボーラー・ブレイド・カメレオン・愚か者・マスメディア / 属性: 双子・レッドラバーズ・イエローラバーズ・ブルーラバーズ・グリーンラバーズ・ホワイトラバーズ・パープルラバーズ・片思い・ノーティス・アブソーブ
    - [SuperNewRoles](https://github.com/ykundesu/SuperNewRoles): 天秤・ミーティングシェリフ・賢者・村長・イビルギャンブラー・波動砲・ペンギン・突き落とし師・侍・フリーター・波動砲ジャッカル・弾・陰陽師・式神・パブロフの犬・スペランカー・マグロ・ノヴァ (波動砲が元)・黒猫・ブラックサンタ・魔術師・キューピッド・ダブルキラー・イビルムービング・爆ぜ師・マッドスーサイド・ミニマリスト・ムービング・ナイス猫又・ナイステレポーター・ロケット・サンタ・スラッガー・スパイダー・自殺願望者・サバイバー・テレポーター・トイレファン
    - [TownOfHost-Pko](https://github.com/satokazoku/TownOfHost-Pko): ナイスワーカホリック・波動砲シェリフ・ワルキューレ・イビルリンカー・ヘイトキラー・タイムリーパー・スタンドマスター・スタンド・ゾンビ・ホオジロザメ・盲信者・プクプク・加虐者・アマテラス・子方・独裁者・チャッター・イビルスタンドマスター・ジェイラー・地蔵・魔法少女・マスマーダー・霊媒師・牛乳屋・ナイスイレイサー・ナイスリンカー・ルーラー・スクラッチャー・あやしい占い師・被虐者
    - [ExtremeRoles](https://github.com/yukieiji/ExtremeRoles): アサシン・マーリン・エボルバー・イーター・マジシャン・スレイヴドライバー・モニカ
    - [Nebula on the Ship](https://github.com/Dolly1016/Nebula-Public): デストロイヤー・妖狐・子狐・背徳者・クリーナー・ギムレット・ジキルとハイド・ナイストラッパー・オボルス
    - [Revolutionary Host Roles](https://github.com/sansaaaaai/Revolutionary-host-roles): リローダー・インセンダー・スタッフ
    - [The Other Roles: GM Edition](https://github.com/yukinogatari/TheOtherRoles-GM): ペスト医師
    - [TheOtherRoles](https://github.com/TheOtherRolesAU/TheOtherRoles): ヴァルチャー・ブーストライター・カモフラージャー・イレイサー
    - [TownOfHost_Y](https://github.com/Yumenopai/TownOfHost_Y): アドミニスター・キャンドルライター・決闘者
    - TownOfHost_Temp: 検死官・鍵師・歩爆魔
    - [Town of Host: Enhanced](https://github.com/EnhancedNetwork/TownofHost-Enhanced): マリオ・スウーパー
  - 役職の共通の仕組み (ダブルトリガー・ワンクリックのファントムボタン・部屋のタスク・自投票・演出の送り方など)
  - マジックバリアのアイデア
  - 放置の検出の流れ
  - 結果画面からロビーへ戻る時の再試行と、自動スタートで人数と外見が落ち着くのを待つ条件
  - 投票の残り時間の知らせと MVP の発表
  - 配信のコメントでのマップ投票
  - OBS 用に手元で小さな HTTP サーバーを立ててページを出す形
  - 設定を名前で変えるコマンド
  - 役職ごとの、試合の始まりだけのキルクール
  - 役職ごとの「猿 (勘キル) 禁止の警告」の設定
  - 二つ名の交換 (/ti t)
  - 鯖との接続が少し止まっても切れないよう、切断までの待ちを延ばす仕組み
  - ロビーの投票とプリセットの投票
  - 戦績を /me で見せる形
  - Discord の Webhook の設定の画面
  - 部屋の作り直しで LAN の部屋になった時の扱いと、N 試合ごとの作り直し
  - 配信の観客席 (席の並び・入場と退場・仕草・跳ね・光り方) と、観客席の右に貼るコメントの板 (ロビーでは開始のボタンをよける置き方)
  - ホストの操作盤の、閉じた時のボタンを絵で出して OnGUI を止める作り
  - 連勝の通知・設定の変更の通知・役職ごとの勝率 (/rw)
  - メニューの切り替えの動き・ペンギンに引きずられる見た目
  - ミラHQのベントの区切り
  - 役職辞典の見せ方と、役職の説明に出す出どころ (From)
- [TownOfHost-Pko](https://github.com/satokazoku/TownOfHost-Pko)
  - 神・ウォーロック・ワーカホリックの細かい設定 (TownOfHost-hamo 経由)
  - 前の試合の人の再入室の検知
  - モデレーターにコマンドを渡す仕組み
  - ルールの表示と設定 (/rule)・名前の色と大きさ (/nc /ns)・8ball・サイコロ (/1d6 の形)
- [TownOfNext](https://github.com/TownOfNext/TownOfNext)
  - チャットの入力欄の文字数の上限を広げる方法
- [TownOfHost-K](https://github.com/KYMario/TownOfHost-K)
  - 属性の細かい値の設定 (TownOfHost-hamo 経由)
  - シーア・アーソニスト・メイヤー・メアー・花火職人・ライター・マフィア・スナイパー・ヴァンパイア・ベイト・ディクテーター・イビルハッカーなどの、役職ごとの細かい設定 (TownOfHost-hamo 経由)
  - プレイヤー情報 (NetworkedPlayerInfo) の同期
  - YouTube ライブのコメントの読み取り (配信のチャット欄のページから鍵と続きの値を取る方法・End K not 経由で参照)
  - 入室の確認 (フレンド以外・初期名・キック後の入り直し)
  - アドミン・カメラ・バイタルの使用時間の制限
  - 会議の画面の左上の、日数と会議の理由の表示
  - 試合の結果を Discord の Webhook へ送る機能
  - 日ごとのゲームの記録の形
  - 試合後の戦績の記録
  - 生存人数でのベント禁止とベントの滞在時間の上限
  - 本編の設定の刻みとインポスター人数の幅 (0〜15 人)
  - 役職の説明の画面
  - タスクバトルとサドンデスのモード
  - キルクールの変更・全員の呼び寄せ・タイマー・勝者の指定・会議を開く・生き返らせるのコマンド (/kc /apt /timer /sw /fm /rev)
  - 初回の会議・インサイダーモード・実験モード
  - 幽霊の設定・会議と投票の表示の設定・はしごとジップラインの死
  - 会議で /cmd 無しのコマンドを他の人に見せない方法 (MOD なしのプレイヤーごとに他の人を死亡扱いで送る)
  - サボタージュの設定 (勝ちの役職・時間切れの全滅・通信妨害と停電に触れない時間)
  - マッドメイトの設定 (光源・月・インポスターが見える)・化け狐の復讐の設定
  - エアシップの足場とアップロードのタスク・共通タスクの再配布・キルクールの一括設定
  - 投票結果を見る設定・結果画面の勝因・機器の制限の追加の設定
- [TownOfHost-Zero](https://github.com/botsu221211/TownOfHost_Zero)
  - 準備OK (ロビーで準備ができた人の名前に印を付ける) のアイデア
- 設定画面の「プリセット」の「他の MOD から」で使う、設定の番号と名前の表 (`Resources/PresetTables`)
  - TownOfHost-K・TownOfHost-Pko・TownOfHost-hamo・TownOfHost-Shell・TownOfHost-Zero・TownOfHost_Y・End K not の設定から作成
- [Town Of Host For E](https://github.com/AsumuAkaguma/TownOfHost_ForE)
  - YouTube ライブのコメントの読み取り (TownOfHost-K が参考にした元)
- [Unity Doorstop (Pietrodjaowjao 版)](https://github.com/Pietrodjaowjao/UnityDoorstop) (LGPL-2.1・元は [NeighTools/UnityDoorstop](https://github.com/NeighTools/UnityDoorstop))
  - 配布物に入れる Unity Doorstop (Endless Host Roles の配布物から取った)
- [Il2CppInterop (Pietrodjaowjao 版)](https://github.com/Pietrodjaowjao/Il2CppInterop) (LGPL-3.0・元は [BepInEx/Il2CppInterop](https://github.com/BepInEx/Il2CppInterop))
  - 配布物に入れる Il2CppInterop (フィールドの書き込みを write barrier に通す版。`tools/Il2CppInterop/il2cppinterop.patch` を当ててソースから作る)
- [Mersenne Twister](http://www.math.sci.hiroshima-u.ac.jp/m-mat/MT/emt.html) (松本眞・西村拓士、BSD-3-Clause)
  - 乱数のメルセンヌ・ツイスタ (著作権表示と許諾文は `Modules/Random/MersenneTwister.cs` の先頭)
- [Freesound](https://freesound.org) (CC0)
  - 波動砲の発射音 (`Resources/Sounds/hadouho_fire.wav`) に重ねた録音 6 本: SamsterBirdies [580040](https://freesound.org/s/580040/)・CHallSmith [870746](https://freesound.org/s/870746/)・magnuswaker [528258](https://freesound.org/s/528258/)・The_Chemical_Workshop [403253](https://freesound.org/s/403253/)・el_boss [853286](https://freesound.org/s/853286/)・Robo9418 [841831](https://freesound.org/s/841831/)
- (Skeld.net)
  - エスカレーショナー/Escalation Gamemode・シンクロカラーモード/twin,50-50,clone Gamemode
- 中国語翻訳: fivefirex・ZeMingOH233
