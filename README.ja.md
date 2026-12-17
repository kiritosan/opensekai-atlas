<img src="docs/images/app-icon.png" width="96" alt="Open Sekai Atlasのアイコン" />

# Open Sekai Atlas

[简体中文](README.md) · [English](README.en.md) · **日本語**

Open Sekai Atlasは、ユーザーが作った譜面を中心に楽しめる、オープンソースの縦スクロール型音楽ゲームです。ゲーム内で譜面を検索し、試聴してからダウンロードできます。手持ちの楽曲パックをインポートすることもできます。ライブラリにダウンロードした譜面はオフラインでプレイできます。AndroidとiOS / iPadOSに対応しています。すべての機能を無料で利用でき、広告も会員登録もありません。

このプロジェクトは[cubeww/OpenSekai](https://github.com/cubeww/OpenSekai)をベースに、大規模なリファクタリングと機能拡張を行ったものです。

**現在のバージョン 1.1.6** · [ダウンロード（Android / iOS）](https://github.com/Whirlw/opensekai-atlas/releases) · [譜面の遊び方](docs/guides/play-a-chart.md)

ゲームのUIは、原文の中国語（簡体字）に加えて12言語に対応しています。12言語の翻訳はすべて機械翻訳です。英語と日本語は全ページのレイアウトを確認済みで、残りの10言語は一部のみ確認しています。翻訳に気になる点があれば、「設定」の「言語」ページにある「翻訳の改善を提案」からお知らせください。リンク先のドキュメントの多くは中国語です。

## 機能

### モダンなUI

ダークでフラットなデザインで、表示中のジャケットに合わせてアクセントカラーや光の演出が変わります。「ホーム」「ライブラリ」「サーバー」、リザルト、「ショップ」では、カードとボタンのデザインを統一しています。ページを切り替えたり、カードを展開したり、ボタンを押したりすると、軽く弾む短いアニメーションが入ります。起動画面、リザルト、段位認定、実績解除にはそれぞれ専用の演出があります。「ショップ」では12種類のテーマから選んで、配色やカードの形を変えられます。[UIスタイルガイド](docs/reference/ui-style-guide.md)

<img src="docs/images/promo/ja/ui.webp" width="640" alt="新しいUI：ライブラリ、サーバー、ショップ、設定などの画面" />

### ゲーム内で譜面を探す

Sonolusサーバーを追加すると、「おすすめ」をチェックしたり、キーワードや絞り込みで譜面を探したりできます。譜面の詳細ページでは、試聴したり、コメントやランキングを確認したりでき、そこから譜面をダウンロード・更新したり、すぐにプレイしたりできます。未ダウンロードの譜面も「そのままプレイ」で遊べて、プレイ後にライブラリへ保存することもできます。譜面配布サイトも追加できます。[サーバーの使い方](docs/guides/server-chart-downloads.md)

<img src="docs/images/promo/ja/servers.webp" width="640" alt="Sonolusサーバーを追加して譜面を探し、試聴・ダウンロード・プレイ" />

### Next SEKAI系の譜面にネイティブ対応

Open Sekaiの楽曲パックと、Next SEKAI、Next RUSH、NextRUSH+の譜面に対応しています。Next SEKAI公式サーバーの譜面は、直接プレイすることも、ライブラリにダウンロードすることもできます。内蔵エンジンはソフラン、カーブするロングノーツ、カラーガイド線、下フリック、ダメージノーツに対応しています。ステージが動く譜面やノーツの高さが0以外の譜面のうち、互換性チェックに合格したものは、デフォルトでNext SEKAIエンジンでプレイします。[サーバーでのプレイとダウンロード](docs/guides/server-chart-downloads.md) · [NextRUSH+互換性一覧](docs/architecture/next-rush-compatibility.md) · [楽曲パックの形式](docs/architecture/chart-package.md)

<img src="docs/images/promo/ja/charts.webp" width="640" alt="Next SEKAI系の譜面：カラーガイド線、下フリック、ダメージノーツ" />

### リソースパックと操作感

リソースパックをインポートすると、ノーツの見た目、ヒット演出、判定表示、レーン、HUD、効果音、背景をカテゴリごとに差し替えられます。「組み合わせ」では、異なるリソースパックの素材を組み合わせることもできます。「ノーツ速度」「判定タイミング」「同時押し線」のほか、2D MVの明るさやBGM・効果音の音量を調整できます。フレームレートは画面のリフレッシュレートに合わせるか、90、120、144、165、185、240 FPSのいずれかを上限に設定できます。実際のフレームレートは端末によって異なります。ProMotion対応のiPhoneとiPadでは、最大120 Hzでプレイできます。[リソースパック画面](docs/architecture/resource-pack-screen.md) · [設定項目](docs/reference/live-settings.md)

<img src="docs/images/promo/ja/skins.webp" width="640" alt="リソースパック：ノーツの見た目、ヒット演出、判定表示、背景" />

### Ranking Scoreと実績

リザルトにはスコア、スコアランク、最大コンボ、判定の内訳が表示されます。手動プレイで最後までプレイした譜面の成績は端末に保存されます。Best 30に入った譜面のポイントの合計がRanking Scoreとなり、スコア帯に応じたランクバッジが表示されます。プレイを重ねると、実績を解除したり、メダルやアイコンを獲得したりできます。[実績のルール](docs/reference/achievement-rules.md)

<img src="docs/images/promo/ja/ranking.webp" width="640" alt="ALL PERFECTのリザルト、Ranking Scoreに応じたプレイヤーランク、実績" />

### 段位

複数の譜面を選び、合格条件を設定して段位を作れます。収録した譜面を連続でプレイし、合格すると段位メダルがもらえます。段位はテキストとしてコピーして共有でき、受け取った人はテキストを貼り付けるだけで段位を保存できます。段位をコピーしてゲームに戻ると、インポートするかどうかを確認するメッセージが表示されます。

<img src="docs/images/promo/ja/dan.webp" width="640" alt="段位を自由に作ってシェア" />

### その他

- **手動プレイとオートプレイ**。手動プレイでは、タップ、ロングノーツ、フリック、トレースに挑戦できます。オートプレイでは、譜面全体の演出を楽しめます。プレイ中に一時停止、再開、リトライができます。
- **クリップ練習**。譜面から練習したい区間を切り出し、速度を順番に変えながら繰り返し練習できます。
- **ショップ**。プレイで獲得したコインを、アイコンやテーマ、動く背景と交換できます。
- **ライブラリの管理**。楽曲パックをインポート・エクスポート・削除できます。タイトル順、レベル順、更新日時順に並べ替えたり、グリッド表示とリスト表示を切り替えたりできます。並び順、グループ分け、表示形式は記憶されます。Open Sekaiの楽曲パック（`.oskp`、または同じ形式の`.zip`）に対応し、デスクトップ版のエディタではフォルダもインポートできます。
- **Ranked譜面の申請**。ほかのSonolusサーバーにある譜面は、このリポジトリでIssueを作成してRankedへの登録を申請できます。承認されると次のバージョンでRankedになり、その譜面の成績がRanking Scoreの計算対象になります。[Rankedの申請](CONTRIBUTING.md#申请-ranked)
- **オリジナル段位メダルの申請**。自分で作って内容を確定した段位には、専用の描き下ろし段位メダルを申請できます。承認されると、次のバージョンでそのメダルが追加されます。[段位の特別メダル](CONTRIBUTING.md#段位特殊奖牌)
- **リソースパックエディタ**。ブラウザでリソースパックを作成・編集でき、譜面を再生しながらノーツや判定テキスト、ヒット演出をプレビューできます。編集が終わったらZIP形式でエクスポートし、そのままゲームにインポートできます。[オンラインで使う](https://opensekai-skin-editor.pages.dev/) · [ソースコード](https://github.com/Whirlw/opensekai-skin-editor)

## はじめかた

1. [GitHub Releases](https://github.com/Whirlw/opensekai-atlas/releases)から、お使いの端末に対応するインストールファイルをダウンロードします。
   - **Android**：`OpenSekaiAtlas-v<バージョン>.apk`をダウンロードし、そのままインストールします。Android 8.0（API 26）以降のARM64端末に対応しています。
   - **iOS / iPadOS**：`OpenSekaiAtlas-v<バージョン>-unsigned.ipa`をダウンロードします。iOS 16.0以降が必要です。App Storeでは配信しておらず、IPAファイルは未署名です。Sideloadly、AltStore、SideStoreのいずれかを使い、自分のApple IDで署名してインストールしてください（無料アカウントの場合は7日ごとに再署名が必要です）。TrollStoreに対応した端末なら、そのままインストールできます。[iOSへのインストール方法](docs/operations/ios-build.md#安装)
2. 楽曲パックがある場合は、「ホーム」から「ライブラリ」を開き、「インポート」をタップして`.zip`または`.oskp`ファイルを選びます。新しい譜面を探すときは、「ホーム」から「サーバー」を開いて利用するSonolusサーバーを追加し、譜面の詳細ページでダウンロードまたはプレイします。[サーバーの使い方](docs/guides/server-chart-downloads.md)
3. 「ライブラリ」で「手動プレイ」か「オートプレイ」を選びます。初めてプレイするときは、「設定」で「ノーツ速度」と「判定タイミング」を調整できます。

## ソースから実行する

**Unity 6000.7.0f1**でリポジトリを開き、`Assets/Game/Scenes/Library.unity`を開いて「Play」をクリックします。[環境と実行](docs/getting-started/build-and-run.md) · [Androidビルド](docs/operations/android-build.md) · [iOSビルド](docs/operations/ios-build.md) · [開発ドキュメント](docs/README.md) · [開発への参加方法とIssueの報告](CONTRIBUTING.md)

## ライセンス

コードにはMITライセンスを、源ノ角ゴシック（Source Han Sans）にはSIL Open Font License 1.1を適用しています。同梱の画像・音声素材は、自作のものかCC0で公開されているものです。サードパーティ製のライブラリや素材は、それぞれのライセンスに従って配布しています。コミュニティで配布されている楽曲パックに含まれる楽曲、譜面、ジャケットには、それぞれの利用許諾条件が適用されます。[MITライセンス](LICENSE) · [素材の出典一覧](docs/operations/asset-provenance.md)
