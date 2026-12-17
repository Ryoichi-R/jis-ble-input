# XIAO nRF52840 Sense / JIS BLE Keyboard 0.2.2

## 0.1.x・0.2.0・0.2.1から更新するとき

FW 0.2.0（アプリ1.22.0の試験版）は絶対座標でポインターを動かす方式で、受信Windowsではポインターが動きませんでした。FW 0.2.2は普通のマウスと同じ相対移動で左上の隅へ寄せます。マウスの定義が変わるため、0.2.0から更新する場合も、手順4のとおり受信PCで登録し直してください。

1. 旧版のZIP（元のFWを含む）を復旧用に残し、Windows ARM64版1.23.0を新しいフォルダーに展開します。1.22.1以前のアプリはFW 0.2.2に対応しません。
2. 下の「使い始めるまで」の1～3で対象基板を確認し、手順5のUF2または手順4の開発用DFUのいずれか一方でアプリ領域だけを書き換えます。bootloaderやSoftDeviceは変更しません。
3. 0.2.0から更新する場合は試験送信せず、先に次の手順4で再登録します。0.2.1からの更新ではHID定義が同じです。その他の登録済みの場合はまず「再接続」を試します。空のメモ帳に短文を送信して、クリックや文字選択を伴わずポインターが左上へ移り、その後で入力できるか確認します。キーボードとマウス両方の認識が必要です。
4. 受信PCが以前の定義を保持してマウスを認識しない場合、または0.2.0から更新した場合は、別の操作用キーボード・マウスを確保し、対象を確認してアプリで「基板の登録を解除」し、受信PCのBluetooth設定から対応する機器を削除します。下の「使い始めるまで」の手順6で登録し直してから試験送信します。登録解除により以前のペアリング情報は失われます。
5. 旧版に戻す場合は、保存した同じ基板用の旧UF2を手順5で書き戻します。アプリ1.23.0は旧FW 0.1.xでも利用できます（0.2.0は除く）。必要なら同様に再登録します。

「設定」の「送信前にポインターを左上へ自動移動する」は初期値がオンです。オフではキーボードだけで送信できます。オンのときの移動は送信の開始時だけです。起動・再接続、IME準備、一時停止後の続行、完了時には移動しません。自動移動がオンでマウス通知が利用できない場合やBootモードでは、本文の前に停止します。実際の移動先やフォーカスは受信PCで確認してください。

アプリ1.23.0に対応するXIAO nRF52840 Sense（通常時PID 8045）用FW 0.2.2です。登録を保存する前に既存の登録ファイルを削除します。登録解除時に保存ファイルを削除できない場合は失敗を返します。USB protocol 1を使用します。続く実機受入記録は旧FW 0.1.0についてのものです。実機受入に使用した配布ZIPは `jis-ble-input-1.7.0-xiao-preview.7-win-arm64.zip` です。2026-11-05〜06にWindows ARM64標準ドライバー（usbser）での接続、DFUによる書込、BLE接続、受信Windowsでのキーボード分類と再起動後の維持、日本語・混在文の入力、停止・接続障害からの復帰を利用者報告で確認しました。試験範囲はアプリ同梱の `VALIDATION.md` を参照してください。

## 使い始めるまで

必要機材はXIAO nRF52840 Sense 1台、データ通信対応USB-Cケーブル、送信Surface、Bluetooth LE対応の受信Windowsとその操作用キーボード。Senseのマイク・IMUはFWで使わない。通常版/Plus、はんだ付け、電池、追加無線アダプターはこの構成に含めない。

1. アプリと旧版をトレイから終了する。基板の型番を現物で確認する。通常時USBはVID2886/PID8045、bootloaderは0045（通常版8044/0044を使わない）。初回は基板1台だけを接続する。
2. 既存アプリが入っている場合は、元の書込用ファイル・版・ハッシュを別に保持する。この手順は現物から既存フラッシュやbond/keyを吸い出さない。初期状態へ完全に戻すバックアップを取得したとは扱わない。
3. 基板のRESETを素早く2回押し、bootloaderのCOM番号とUSBシリアル番号を確認する。`INFO_UF2.TXT`が見える場合はBoard-IDとSoftDevice情報も確認し、Sense版・S140 7.3.0と一致しなければ止める。基板の旧bootloaderを推測で更新しない。[Seeed手順](https://wiki.seeedstudio.com/XIAO_BLE/)
4. 開発workspaceでは次のdry-runを使う。COM番号・16桁serialは現物の値へ置き換える。dry-runでも対象を検査するが、COMを開かない。`-Apply`を付けた実行だけがアプリ領域を書き換える。

```powershell
pwsh -NoProfile -File scripts/Flash-Firmware.ps1 -Port COM7 -BoardSerial 0011223344556677
# 対象・復旧用ファイルを確認してから、同じ引数に -Apply を追加する。
```

5. UF2ドライブが正しいSense版基板と確認できた場合は、配布候補の`xiao-nrf52840.ino.uf2`を手動コピーする方法もある。コピー先を自動推測しない。UF2はnRF52840 family ADA52840、開始27000のアプリ領域だけ。bootloader/SoftDevice/UICRを含まない。[Adafruit UF2仕様](https://github.com/adafruit/Adafruit_nRF52_Bootloader#making-your-own-uf2)
6. 通常起動に戻ったらJIS BLE Inputの「設定」→「送信方式」→「XIAO（USB接続）」を選び、USB基板を選択して「PCを追加」を押す。受信Windowsで60秒以内に`JIS BLE Keyboard XXXX`を追加する。初版の登録は1台。接続後、送信先を選び、まずメモ帳に短文を送る。
7. 受信WindowsのデバイスマネージャーでHIDキーボードとHIDマウスの両方を確認する。名前にKeyboardと表示されるだけでは合格にしない。必要に応じGAP Appearance2A01=03C1も確認する。

HMACは使わず、送信PC上でUSBを操作できるプロセスを信頼する。アプリ非起動時に別プロセスが基板を操作できる。アプリは使用中のCOMを排他的に開く。BLEのJust Worksは暗号化を行うが、MITM認証を保証しない。

## 停止と復旧

「停止」は処理中のUSB要求の応答を待ち、未処理の本文を破棄してゼロ解放とDISARMを試みる。応答が途絶えた場合はUSBを閉じる。結果未確認の場合は受信側の既存キーボードでキー・IME・入力欄を確認する。基板のUSBを外す場合も自動再送しない。復帰後は新規送信として開始する。

書込失敗・アプリが応答しない場合は、RESETを2回押してbootloaderへ戻し、保持した既知の正常アプリimageを再書込する。アプリ領域だけを扱い、フラッシュ全消去、bootloader更新、SoftDevice更新は行わない。bootloaderにも入れない場合はこの手順の対象外で、SWD復旧を自動実行しない。基板の登録変更はアプリの「基板の登録を解除」で1件を明示確認して行う。PC全体のBluetooth登録は消さない。

## 開発と再現

リポジトリのルートでPowerShell7.4以上、Python3.11以上、Windows x64またはARM64を使用する。Arduino CLIとZigはx64版（ARM64では互換実行）、coverage用LLVMはホストに対応する版を使用する。MSVCのC++ヘッダーとWindows SDKが必要。MCU用ツールの固定版は`toolchain.json`、ホスト用LLVMの取得元とSHA-256は`scripts/Get-FirmwareHostTools.ps1`に記録する。グローバルのArduino設定・SDK・ドライバーを変更しない。

```powershell
pwsh -NoProfile -File scripts/Prepare-FirmwareTools.ps1
pwsh -NoProfile -File scripts/Test-XiaoContract.ps1
pwsh -NoProfile -File scripts/Test-Firmware.ps1
pwsh -NoProfile -File scripts/Build-Firmware.ps1
```

初回prepareは公式サイトからダウンロードする。以後build/testはキャッシュだけを使う。ビルド中に基板は開かない。旧GCCのMAX_PATH制約のため同じ固定コンパイラーをキャッシュ直下`gcc9`へコピーする。出力は`_internal/build-cache/firmware/build/`、.hex/.zip/.uf2とreceiptにハッシュを保存する。`Test-FirmwareImage.py`でIntel HEX checksum・範囲・UF2 family/範囲/HEX一致を検査する。失敗後は古いreceiptのハッシュと一致しないため書込・梱包を拒否する。

対象SDKは1.1.13のBluefruit 0.21.0とTinyUSB 1.7.0。上流masterのAPIを無条件には使用しない。BLECharacteristicの待機型notifyを避け、単一loopがSoftDeviceの非ブロッキング通知を呼ぶ。SEC_PARAMS_REQUESTの窓外拒否だけSDKへ追加し、変更はworkspace内に限定する。patch前後のハッシュはビルドで検査する。

自動検証と実機検証は別。初回にUSB serial/HELLO一致、書込・復旧、広告/GATT/分類、JIS/US ASCII95文字と日本語、100/1000/5000単位、CapsLock・Boot/Report・suspend、USB/BLE抜去・再接続・停止、長時間トレイ滞在を現物で確認する。C++の`-Wall -Wextra -Werror`はホストテスト（Zig、C++11）で適用する。2026-11-06から`Test-Firmware.ps1`がLLVM 23.1.2（`Prepare-FirmwareTools.ps1`でホスト対応版を取得。対応するMSVC C++開発ツールが前提。ARM64版の展開にはzstd CLIも必要）で`src/*.h`の行coverageを計測し、90%未満で失敗する（初回99.43%。`.ino`のSDK境界は対象外）。C++書式は`.clang-format`と`scripts/Test-FirmwareFormat.ps1`で検査する。ホスト検証では `-Enforce` を使い、書式不適合を失敗として扱う。workspace共通formatterにはC++用adapterがない。カバレッジと書式の結果はhost-testsのreceipt、実機の結果はアプリ同梱のVALIDATION.mdに記録する。

## ライセンスと再ビルド資料

descriptorは既存MIT原文を保持する。SDKはArduino LGPL2.1以降、Bluefruit/TinyUSB/FreeRTOS等のMIT、Nordic独自条件、その他同梱条件が混在する。すべてMITとは扱わない。候補には採用SDK原本アーカイブ、license/notice、アプリのFW sourceとスクリプト、ELF/objectを含める。SDKはNordic IC用。配布候補はローカル検証用で、公開の監査・許可を意味しない。
