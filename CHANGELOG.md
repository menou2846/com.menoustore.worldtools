# Changelog

## [1.6.0] - 2026-12-26

- `com.menoustore.programtablet`(v0.1.0): 手に持って読めるパンフレット型のタブレットを追加
- World Gimmicksを3つのパッケージに分割: `com.menoustore.voicezone`(v0.1.0) / `com.menoustore.reversiblepanel`(v0.1.0) / `com.menoustore.fademirror`(v0.1.0)。中身は同じ
- `com.menoustore.worldgimmicks` は一覧から外した。入れている場合は、上の3つのどれかを入れると自動で外れるので、使っているものをすべて入れる

## [1.5.0] - 2026-12-26

- `com.menoustore.visitorsboard`(v0.1.0): 来場者ボードと人数の推移グラフを追加
- `com.menoustore.smartteleport`(v0.2.0): 暗転つきのテレポートを追加
- `com.menoustore.worldgimmicks`(v0.1.0): 声の届く範囲の調整、両面パネル、濃さを変えられるミラーを追加
- `com.menoustore.credittools`(v0.1.0): クレジット掲示板と素材の管理ツールを追加
- `com.menoustore.particlerangetrigger`(v1.0.3): 範囲内の人が退出したりワープしたりした時に、パーティクルが出たままになる問題を修正
- `com.menoustore.stagecameratrigger`(v1.1.1): 胸の高さだけなど薄い範囲で、中に人がいてもカメラが止まることがある問題を修正

## [1.4.0] - 2026-12-26

- `com.menoustore.stagecameratrigger`(v1.1.0) / `com.menoustore.particlerangetrigger`(v1.0.2): VCCから入れるとスクリプトが読み込まれず、Prefabが動かない問題を修正
- `com.menoustore.stagecameratrigger`(v1.1.0): カメラが動く範囲を床の枠と文字で見せる「床ガイド」を追加。範囲内の人が退出したりワープしたりした時に、カメラが動いたままになる問題を修正
- VCC / ALCOMに表示されるリポジトリ名を `menou-store World Tools` に変更(IDとURLは変更なし)

## [1.3.2] - 2026-12-26

- `com.menoustore.mantislodbatch`(v1.1.2): 共通認証`com.menoustore.license`の指定を`1.0.0`固定から`>=1.0.0 <2.0.0`に変更。認証を1.0.1以降へ更新しても競合警告が出ないようにした。機能・コードの変更なし

## [1.3.1] - 2026-10-07

- `com.menoustore.mantislodbatch`(v1.1.1)のメニューを`Tools/軽量化検証/Mantis LODを一括生成`から`Meno Tools/Mantis LOD一括生成`に変更(README追従)

## [1.3.0] - 2026-09-17

- リポジトリをPrivateからPublicへ変更(GitHubアカウント不要でインストール可能に)
- `com.menoustore.mantislodbatch`(v1.1.0)に認証ゲートを追加(Fanbox限定・パスワード認証必須)。`com.menoustore.license`に依存
- `com.menoustore.stagecameratrigger`(v1.0.1)/`com.menoustore.particlerangetrigger`(v1.0.1)は無料のまま
- 全パッケージのdisplayNameを`[menotool]`表記から`[worldtools]`表記に修正(元は誤ったコピー元表記)

## [1.2.0] - 2026-08-19

- `com.menoustore.mantislodbatch`(Mantis LOD一括生成エディタ拡張)を追加

## [1.1.0] - 2026-08-07

- `com.menoustore.particlerangetrigger`(パーティクル省エネトリガーギミック)を追加

## [1.0.0] - 2026-08-07

- 初回リリース。`com.menoustore.stagecameratrigger`(舞台カメラ省エネトリガーギミック)を追加
