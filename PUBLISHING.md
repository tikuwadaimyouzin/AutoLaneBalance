# AutoLaneBalance — Paradox Mods公開手順

確認日：2026年12月6日。対象リポジトリ：`G:\CS2mod\AutoLaneBalance`。
この文書は公開作業用です。コマンド例の公開処理は、実行するとParadox Modsへ送信されます。

## 1. 現在の状態と公開前に用意するもの

現在のModバージョンは **0.5.1**、対応ゲームは **1.7系**、依存先は **Traffic 0.2.14（Mod ID：80095）** です。
設定画面は標準12言語に対応し、未対応言語・不足した翻訳項目は英語で表示します。

公開情報は `Code/Properties/PublishConfiguration.xml` にあります。現状の確認結果は次のとおりです。

| 項目 | 現状／準備すること |
|---|---|
| 公開名 | `Auto lane balance`。公開時に使う表記を確定する |
| バージョン | `0.5.1` |
| 対応ゲーム | `1.7.*`。公開時の実ゲームでも確認する |
| 依存Mod | 説明文にはTrafficを記載済み。配布システム用のDependency要素は未設定 |
| 公開Mod ID | 未設定。初回公開後に取得・保持する |
| サムネイル | 確定画像を `Code/Properties/Thumbnail.png` に配置済み。XMLにも指定済み |
| スクリーンショット | XMLで未指定。必要に応じて画像を用意する |
| タグ・ソースへのリンク | XMLで未設定 |
| ライセンス | リポジトリ直下にLICENSEファイルなし。ソースの再利用条件を明示したい場合は選定する |

サムネイルは確定済みの正方形PNGを `Code/Properties/Thumbnail.png` に配置しています。スクリーンショットには適用前後の車線接続、双方向道路、バスレーンの例があると機能を伝えやすくなります。画像のサイズ・容量条件は公開時の画面でも確認してください。

## 2. 公開情報を整える

`Code/Properties/PublishConfiguration.xml` の既存のPublish要素内へ、必要な項目を追記します。次は未設定項目の追記例であり、ファイル全体を置き換えるものではありません。サムネイルの指定は既に設定済みのため、重複して追加しません。

```xml
<Screenshot Value="Properties/Screenshots/Before.png" />
<Screenshot Value="Properties/Screenshots/After.png" />
<Tag Value="Code Mod" />
<Dependency Id="80095" DisplayName="Traffic" Version="0.2.14" />
<ExternalLink Type="github" Url="https://github.com/tikuwadaimyouzin/AutoLaneBalance" />
<ChangeLog>Initial public release.</ChangeLog>
```

画像の項目は実際に用意したファイルだけ指定します。この手順では後述のとおり `Code` フォルダーから公開コマンドを実行し、画像パスもそのフォルダーを基準にします。

Trafficを説明文に書くだけでは、配布側の依存関係指定にはなりません。公開後のページとゲーム内で、必須ModとしてTrafficが認識されていることを確認してください。現在のコードはTraffic 0.2.14を対象としているため、説明でも「最新版ならどのバージョンでも動く」とは案内しません。

初回公開では `ModId` を追加する必要はありません。他ModのIDを転記しないでください。更新時には自分の公開済みAutoLaneBalanceのIDを使います。

説明文には少なくとも次を含めます。

- 通常の3・4方向交差点、一方通行・双方向道路・混在交差点の自動配分。
- Traffic 0.2.14が必須で、デフォルトで自動配分が有効であること。
- 既存の手動接続を保護し、バス経路を追加、路面電車の軌道接続を保持すること。
- 対象外の道路・交差点はREADMEの「対象外・制限」を案内すること。
- 配分は静的な車線配分であり、実交通量に応じた動的最適化ではないこと。
- 自動配分中の「Reset to vanilla」は再び自動配分されること。バニラへ戻す場合は先に自動配分を無効化すること。
- Modを削除するだけでは接続は元に戻らず、Trafficの保存データとして残ること。
- 不具合報告先と `Logs/AutoLaneBalance.log` の場所。

## 3. ローカル検証と正式ビルド

ゲームを終了してPowerShellで実行します。

```powershell
Set-Location 'G:\CS2mod\AutoLaneBalance'

dotnet run --project Tests -c Release -p:NuGetAudit=false
# 成功を確認してから次へ進む

dotnet run --project LocalizationTests -c Release -p:NuGetAudit=false
# 成功を確認してから次へ進む

dotnet run --project Benchmarks -c Release -- --verify-only
# verified: true を確認してから次へ進む

.\build.ps1
```

`build.ps1` は導入済みTraffic.dllを検出し、Mod Post Processorを含む正式ビルドを行い、次のローカルModフォルダーへ配置します。

```text
C:\Users\horah\AppData\LocalLow\Colossal Order\Cities Skylines II\Mods\AutoLaneBalance
```

公開にはこの処理済みフォルダーを使います。`DisablePostProcessors=true` で作った検証用DLLを公開用成果物に使わないでください。ゲーム本体やTrafficのDLL、ソース、認証情報は同梱しません。翻訳JSONはAutoLaneBalance.dll内に埋め込まれているため、別途コピーする必要はありません。

ビルド後、ゲーム内で次を確認し、確認が済んだらゲームを終了します。

- 交差点の新設・改築直後に適用されること。一方通行同士、双方向道路、混在交差点と車線数の違いを確認する。
- 手動接続が保護され、Reset to vanillaが設定どおり動くこと。
- バス経路、路面電車の軌道接続が残ること。
- 日本語・英語などへ切り替えたときに設定名・説明が表示されること。
- テスト用都市を保存し、再起動後に再読込して接続と手動設定を確認すること。
- `Logs/AutoLaneBalance.log` と `Player.log` に新しいエラーがないこと。

実ゲーム確認用にはテスト用都市を使い、確認結果を記録しておくと更新時に比較できます。

## 4. 初回公開

### アカウントとツール

公開者として使用するParadoxアカウントでゲームへログインし、必要な規約への同意を済ませます。Toolchainを更新した場合はPowerShellも開き直してください。

次のコマンドは、このPCに導入されたModPublisherのヘルプと引数を確認したものです。まずパスを準備します。この段階では公開されません。

```powershell
Set-Location 'G:\CS2mod\AutoLaneBalance\Code'
$publisherPath = [Environment]::GetEnvironmentVariable('CSII_MODPUBLISHERPATH', 'User')
$userDataPath = [Environment]::GetEnvironmentVariable('CSII_USERDATAPATH', 'User')
$contentPath = Join-Path $userDataPath 'Mods\AutoLaneBalance'
$configPath = (Resolve-Path '.\Properties\PublishConfiguration.xml').Path

if (!(Test-Path -LiteralPath $publisherPath)) { throw 'ModPublisherが見つかりません' }
if (!(Test-Path -LiteralPath (Join-Path $contentPath 'AutoLaneBalance.dll'))) {
    throw '公開用DLLが見つかりません。先にbuild.ps1を実行してください'
}
```

### 新規公開を実行する

設定・画像・成果物を確認してから、次のコマンドを実行します。**このコマンドが新しいModをParadox Modsへ公開します。**

```powershell
& $publisherPath Publish $configPath -c $contentPath
if ($LASTEXITCODE -ne 0) { throw '公開に失敗しました。出力を確認してください' }
```

自動ログインが使えない場合は表示された案内を確認し、ゲーム側のログイン状態を見直します。パスワードをスクリプト・公開設定・Gitへ保存しないでください。失敗した場合は新しいページが作られていないか確認してから再実行します。

成功後、公開ツールの出力と公開ページでMod IDを確認します。XMLに `ModId` が書き戻されているか確認し、未記録なら次の形式で自分のIDを設定します。

```xml
<ModId Value="自分のAutoLaneBalanceのMod ID" />
```

`ModId` は以後の更新先を指定するために必要です。公開情報を修正したXMLはGitへコミットして保持します。

このリポジトリには現時点でIDEの公開プロファイルがないため、本書ではCLIを使っています。Visual Studio／Riderで公開する場合も、同じ設定ファイルとModPublisherを使用するプロファイルを先に用意します。

## 5. 公開ページと配布版を確認する

[Paradox ModsのCities: Skylines II一覧](https://mods.paradoxplaza.com/games/cities_skylines_2)から自分のModを開きます。

- 公開名、説明、バージョン、対応ゲーム、画像、GitHubリンク、公開状態が正しいことを確認する。
- Trafficが必須依存関係として表示され、ゲームでも導入・有効化されることを確認する。
- 公開版を購読し、対象プレイセットで有効化する。

配布版を試すときはゲームを終了し、ローカルの `Mods\AutoLaneBalance` フォルダーを、例えば `G:\CS2mod\LocalTestDisabled\AutoLaneBalance` へ一時移動します。ゲームが読み込む `Mods` の中で名前を変えるだけにせず、外へ出してください。移動先に既存のフォルダーがある場合は上書きしません。

ローカル版がない状態で再起動し、購読した公開版だけで動作することを確認します。次回 `build.ps1` を実行するとローカル版が再配置されるため、再び公開版と重複しないようにします。

## 6. 次回以降のアップデート

1. 修正・テストを行い、`Code/AutoLaneBalance.csproj` のVersionとXMLのModVersionを同じ新バージョンにする。
2. XMLのChangeLogとリポジトリのCHANGELOG.mdを更新する。対応ゲーム・Trafficが変わる場合はコードと公開情報の両方を確認する。
3. 変更をコミットし、通常の正式ビルドと実ゲーム確認を行う。
4. XMLのModIdが自分の公開済みAutoLaneBalanceを指すことを確認する。
5. 第4節のパス変数を準備し、次を実行する。

```powershell
& $publisherPath NewVersion $configPath -c $contentPath
if ($LASTEXITCODE -ne 0) { throw '新バージョン公開に失敗しました' }
```

更新では `Publish` を繰り返さず `NewVersion` を使います。`Publish` は新規公開用で、別の掲載ページを作る原因になります。

説明や画像など、掲載情報だけを更新する場合は次を使います。コードの更新はNewVersionで行います。

```powershell
& $publisherPath Update $configPath -c $contentPath
if ($LASTEXITCODE -ne 0) { throw '掲載情報の更新に失敗しました' }
```

更新後も公開ページ・配布バージョン・購読版での動作を確認します。公開ツールがXMLを書き換えた場合は差分を確認してコミットします。

## 7. 問題が起きたとき

| 状況 | 確認箇所 |
|---|---|
| 公開ツールのパスが空／見つからない | ゲームのModding Toolchainを確認・更新し、PowerShellを開き直す |
| ログイン・権限のエラー | 公開者アカウント、ログイン状態、規約同意、ツールの出力を確認する |
| 画像が見つからない | Codeフォルダーから実行しているか、XMLの相対パスと実ファイルを確認する |
| 更新先が見つからない | ModIdと所有アカウントを確認する。新規公開で代用しない |
| 配布版でTrafficが見つからない | 依存関係の掲載情報とプレイセット、Trafficの有効化・バージョンを確認する |
| 配布版を試しても以前の動作になる | ローカルMods内に自前ビルドが残っていないか、ログの読み込みバージョンを確認する |

## 参照先

- [Paradox公式：Code ModdingとIDEからの公開](https://www.paradoxinteractive.com/games/cities-skylines-ii/modding/dev-diary-3-code-modding)
- [公開ツール利用例：AutoBulldozer README](https://github.com/ryangils/AutoBulldozer#publish-to-paradox-mods-pdx-mods)
- [Trafficの公開設定例](https://github.com/krzychu124/Traffic/blob/master/Code/Properties/PublishConfiguration.xml)
- このPCのToolchain `Mod.targets`（公開引数・配布対象フォルダー）と `ModPublisher Publish/NewVersion/Update --help`。

ツールの表示名や配布サイトの画面は更新される場合があります。本書の公開コマンドは確認日のローカルToolchainに基づいています。