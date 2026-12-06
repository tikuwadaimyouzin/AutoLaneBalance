# AutoLaneBalanceをParadox Modsへ公開する手順

このPC（`G:\CS2mod\AutoLaneBalance`）から公開するための手順です。

**公開済みMod：[Auto lane balance（170969）](https://mods.paradoxplaza.com/mods/170969/Windows)。現在は初回公開済みなので、更新には後半の「次回、新しいバージョンを公開するとき」を使ってください。ModIdは設定済みです。**
**公開設定・サムネイル・スクリーンショット2枚・Trafficの依存関係は設定済みです。XMLへの追記は不要です。**

公開名は **Auto lane balance [ALPHA]**、公開設定のバージョンは **0.5.6**、依存Modは **Traffic 0.2.14** です。
初回公開の項目は新規Modを作成する場合の参考です。公開済みAutoLaneBalanceの更新でPublishを再実行しないでください。コマンドはPowerShellへ貼り付けます。

## 初回公開

### 1. ゲームを終了してビルドする

```powershell
Set-Location 'G:\CS2mod\AutoLaneBalance'
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

このコマンドは起動したPowerShellだけに実行許可を適用します。PCの実行ポリシーを恒久変更せず、管理者権限も不要です。

最後に「ビルドに成功しました」と表示されれば完了です。
公開するファイルは自動で次のフォルダーへ配置されます。手動でDLLを集めたりZIPにしたりする必要はありません。

```text
C:\Users\horah\AppData\LocalLow\Colossal Order\Cities Skylines II\Mods\AutoLaneBalance
```

### 2. ゲームで動作を確認する

ゲームを起動し、TrafficとAutoLaneBalanceを有効にしてテスト用都市を開きます。
交差点の自動配分、手動設定の保護、設定画面の表示を確認してください。
公開者として使うParadoxアカウントにログインしておきます。確認したらゲームを終了します。

既にこのビルドで確認済みなら、次へ進めます。

### 3. 公開する

**次のコマンドを実行すると、新しいModがParadox Modsへアップロードされます。**

```powershell
Set-Location 'G:\CS2mod\AutoLaneBalance\Code'
& 'G:\SteamLibrary\steamapps\common\Cities Skylines II\Cities2_Data\Content\Game\.ModdingToolchain\ModPublisher\ModPublisher.exe' Publish '.\Properties\PublishConfiguration.xml' -c 'C:\Users\horah\AppData\LocalLow\Colossal Order\Cities Skylines II\Mods\AutoLaneBalance'
```

このコマンドは、設定済みの公開情報・サムネイルと、手順1でビルドしたModを送信します。

成功すると `Mod published with Id=数字` と表示されます。**この数字がAutoLaneBalanceの公開Mod IDです。記録してください。**
エラーが出た場合は、再実行する前にエラー内容と公開ページの有無を確認してください。

### 4. 公開ページを確認してMod IDを保存する

[Paradox Mods](https://mods.paradoxplaza.com/games/cities_skylines_2)で、自分のアカウントの公開Modを開きます。
サムネイル・今回公開するバージョン・スクリーンショット2枚・Trafficの依存関係・GitHubリンクが正しいことを確認します。

次に `G:\CS2mod\AutoLaneBalance\Code\Properties\PublishConfiguration.xml` をテキストエディターで開き、`<Publish>` の直下へ次の1行を追加します。`123456`は手順3で表示された実際の数字に置き換えます。

```xml
<ModId Value="123456" />
```

このPCの公開ツールは成功時にIDを表示しますが、XMLへ自動保存する処理はありません。自分で記録したこのModIdを、次回の更新に使用します。
変更したXMLをコミット・プッシュして保存します。

### 5. 配布されたModを確認する

公開したAutoLaneBalanceを購読し、プレイセットで有効にします。
ゲームを終了した状態で、手順1のローカルModフォルダー `Mods\AutoLaneBalance` を、ゲームが読み込まない場所へ一時移動してください。例：`G:\CS2mod\LocalTestDisabled\AutoLaneBalance`。移動先に同名フォルダーがある場合は上書きしません。

ゲームを起動し、購読した配布版で動くことを確認します。ローカル版と配布版を同時に読み込ませないための作業です。

## 次回、新しいバージョンを公開するとき

1. `Code/AutoLaneBalance.csproj`のVersionと、`Code/Properties/PublishConfiguration.xml`のModVersionを同じ新バージョンへ変更する。
2. XMLのChangeLogとCHANGELOG.mdへ変更内容を書く。
3. ゲームを終了し、初回公開の手順1・2と同じ方法でビルド・動作確認する。
4. XMLに自分のAutoLaneBalanceのModIdが記録されていることを確認する。
5. 次のコマンドで更新する。

```powershell
Set-Location 'G:\CS2mod\AutoLaneBalance\Code'
& 'G:\SteamLibrary\steamapps\common\Cities Skylines II\Cities2_Data\Content\Game\.ModdingToolchain\ModPublisher\ModPublisher.exe' NewVersion '.\Properties\PublishConfiguration.xml' -c 'C:\Users\horah\AppData\LocalLow\Colossal Order\Cities Skylines II\Mods\AutoLaneBalance'
```

**初回はPublish、更新はNewVersionです。更新でPublishを使うと別のModを新規作成してしまいます。**
更新後も公開ページのバージョンと配布版の動作を確認します。`build.ps1`を実行するとローカル版が再配置されるため、配布版を確認する前に再び移動してください。

## 説明・画像だけを更新するとき

コードを変更せず、説明やサムネイルなどの掲載情報だけを更新する場合は、XMLのModIdを確認して次を実行します。

```powershell
Set-Location 'G:\CS2mod\AutoLaneBalance\Code'
& 'G:\SteamLibrary\steamapps\common\Cities Skylines II\Cities2_Data\Content\Game\.ModdingToolchain\ModPublisher\ModPublisher.exe' Update '.\Properties\PublishConfiguration.xml' -c 'C:\Users\horah\AppData\LocalLow\Colossal Order\Cities Skylines II\Mods\AutoLaneBalance'
```

## この手順の確認範囲

2026年12月6日時点で、このPCのModPublisherのヘルプと実装、Mod.targets、リポジトリの公開設定に照合しています。実際のアップロード・認証成功は未確認です。
公開ツールが見つからない場合はゲームのModding Toolchainを確認してください。認証エラーの場合はParadoxアカウントのログイン状態とツールの出力を確認してください。

## Trafficの依存バージョンを変更するとき

`Dependency`要素の`Version`はParadox Mods内の配布版番号です。表示上のバージョン番号ではありません。Traffic 0.2.14は配布版番号30のため、`Version="30"`と指定します。`Version="0.2.14"`は誤りです。Trafficを更新する場合は対応する配布版番号を確認して変更してください。

公開名の`[ALPHA]`と説明文冒頭でアルファ版を表示します。ゲームの公式タグ一覧にはAlphaタグがないため、未対応のタグは追加せず`Code Mod`タグを使います。

## 掲載画像のサイズ

Paradox Modsの掲載画像は1枚2.1 MB以下にしてください。一方通行のスクリーンショットは、元のPNGを残し、同じ解像度の高画質JPEGを掲載用に指定しています。
