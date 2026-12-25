# Meno World Tools (worldtools)

menou-store が公開しているVRChat**ワールド**制作用のツール・ギミック集です(`com.vrchat.avatars`向けの `com.menoustore.tools`/`com.menoustore.menotool` とはSDKが異なるため別リポジトリ)。GitHubアカウント不要で誰でもインストールできます。

- このリポジトリ：[使い方ガイド](docs/usage.md) / [VCC導入方法](#vccvrchat-creator-companionでの導入方法) / [更新履歴](CHANGELOG.md)
- 衣装・アバター・共通制作・パーティクルライブ向け：[Meno Tools](https://github.com/menou2846/com.menoustore.menotool)
- FANBOX限定機能の共通認証：[Meno License Auth](https://github.com/menou2846/com.menoustore.license)

## 含まれるパッケージ

**インストールできること**と**実際に機能が使えること**は別です。🔒が付いているパッケージは、VCCでインストールしても、FANBOXで配布されるパスワードで認証するまではツールの本体機能が動きません。

| 配布区分 | VCCでの表示名（接頭辞 `[worldtools]` は省略） | 内容 |
|---|---|---|
| 🔓 無料 | **[Stage Camera Trigger](docs/usage.md#stage-camera-trigger)** | プレイヤーがトリガーColliderに入っている間だけ舞台カメラを有効化する省エネ監視カメラギミック(UdonSharp) |
| 🔓 無料 | **[Particle Range Trigger](docs/usage.md#particle-range-trigger)** | プレイヤーがトリガーColliderに入っている間だけParticleSystemを再生する省エネギミック(UdonSharp) |
| 🔒 **FANBOX限定(要パスワード認証)** | **[Mantis LOD Batch Generator](docs/usage.md#mantis-lod-batch-generator)** | Mantis LOD EditorのAPIを使いLOD1/LOD2メッシュとLODGroupを一括自動生成するエディタ拡張(要Mantis LOD Editor別途購入) |

必要なものだけ個別にインストールできます。必要な環境は[依存関係](#依存関係)を参照してください。

> 🔒が付いているFANBOX限定ツールを使うには、パスワード認証用に以下の`com.menoustore.license`リポジトリ**も**VCCに追加してください(このリポジトリ単体はインストールしても何も機能しません。上記🔒ツールの依存パッケージとして自動で入ります):
> ```
> https://raw.githubusercontent.com/menou2846/com.menoustore.license/main/index.json
> ```
> パスワードは[FANBOX](https://kannazukimenou.fanbox.cc/)の支援者限定記事で配布しています。

## 依存関係

- Unity 2022.3以降
- Stage Camera Trigger / Particle Range Trigger：VRChat SDK - Worlds 3.5.0以降（UdonSharpを含む）。
- Mantis LOD Batch Generator：Mantis LOD Editor（有償・別途購入）、共通認証。VRChat SDK不要。

## VCC(VRChat Creator Companion)での導入方法

GitHubアカウント不要で追加できます。

1. VCCを開く → `Settings` → `Packages` タブ → `Add Repository`
2. 以下のURLを入力して追加:

```
https://raw.githubusercontent.com/menou2846/com.menoustore.worldtools/master/index.json
```

3. 対象プロジェクトの `Manage Project` 画面に上記パッケージが個別に表示されるので、必要なものだけInstall

## 使い方

全ツールの使い方は[使い方ガイド](docs/usage.md)にまとめています。

## 開発者向け: 新バージョンの出し方

1. 変更したいパッケージの `packages/<name>/package.json` の `version` を上げてcommit・push
2. バージョンタグを作成してpush(全パッケージまとめてリリースされます)

```bash
git tag v1.0.1
git push origin v1.0.1
```

3. GitHub Actions(`.github/workflows/publish.yml`)が全パッケージをzip化し、`index.json` を更新します
4. `Actions` タブでワークフローが成功していることを確認してください

## 注意

ドキュメントのみの変更では配布タグやPublishワークフローを実行しないでください。


開発は必ずこのリポジトリのクローン(`C:\_VPMDev\com.menoustore.worldtools`)で行ってください。VCCでInstallすると対象フォルダの中身がzipの内容で上書きされるため、gitの作業ディレクトリをVCCのインストール先と兼用しないでください。
