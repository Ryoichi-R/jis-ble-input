# XIAO USB protocol 1 / firmware 0.1.0・0.1.1・0.1.2・0.2.1・0.2.2

対象はXIAO nRF52840 Senseとアプリ1.23.1。HMACは利用者の選択により採用しない。USBを開ける送信PCのプロセスを信頼する。CRC・session・USBシリアル番号は送信元認証ではない。

## 接続とフレーム

USB CDC、115200bps、8N1、DTRオン、flow controlなし。通常時VID/PIDは2886:8045。bootloaderの0045は「書込モード」、通常版（8044/0044）・Plus等の他PIDは「対象外」として一覧に表示するが開かない。列挙ではポートを開かず、PnP親デバイスの16桁USBシリアル番号を取得する。HELLOの8バイト基板ID（TinyUSBのserial生成順）との一致を必須にする。COM番号は識別情報として保存しない。1200bps touchは実行しない。

rawフレームをCOBS化し、0x00で終端する。raw上限128バイト、payload上限98バイト、COBS部分上限129バイト（終端込み130）。整数はlittle endian。sessionは.NET Guidの`TryWriteBytes`の16バイトを不透明な列として扱い、文字列表現へ変換しない。

| raw offset | size | 内容                                                                         |
| ---------- | ---- | ---------------------------------------------------------------------------- |
| 0          | 1    | version = 1                                                                  |
| 1          | 1    | command                                                                      |
| 2          | 2    | payload長                                                                    |
| 4          | 16   | USB openごとの乱数session                                                    |
| 20         | 4    | sequence                                                                     |
| 24         | 4    | BLE generation                                                               |
| 28         | 可変 | payload                                                                      |
| 末尾       | 2    | 直前までのCRC-16/CCITT-FALSE（poly1021、initFFFF、refin/out false、xorout0） |

250ms以上途切れた部分フレーム、長すぎるフレームは次の終端まで破棄する。不正CRC・形式・session・sequence・世代・未知commandで非ゼロ処理を破棄し、再HELLOを要求する。アプリは不正応答・timeout・書込開始後の取消で実USBハンドルを閉じる。キー入力commandは自動再送しない。

## 要求・応答

| ID  | 要求         | payload / 動作                                                                       |
| --- | ------------ | ------------------------------------------------------------------------------------ |
| 1   | HELLO        | 空。sequence0。以前のARM・未処理通知を破棄し、接続先がReadyならゼロ通知後に応答      |
| 2   | STATUS       | 空。最新状態。世代の更新を取得できる                                                 |
| 3   | ARM          | 空。現行世代、Ready、CapsLockオフまたは未取得を要求。ゼロ通知後に送信を許可          |
| 4   | REPORT       | 8バイト。modifier、予約0、6キー。Usage上限91。Report IDを先頭に足さない              |
| 5   | RELEASE      | 空。全ゼロ。通常のkey-upではARMを維持。未処理非ゼロを中断する場合はARMも失効         |
| 6   | DISARM       | 空。ARM失効・未処理非ゼロ破棄・ゼロ通知。停止と転送終了に使う                        |
| 7   | PING         | 空。STATUSと同じ。アプリは250msごとに送る                                            |
| 8   | PAIRING_OPEN | 空。登録なし・ARMなし・通知待ちなしの場合だけ60秒の登録窓を開く                      |
| 9   | CLEAR_BOND   | 空。登録1件の解除。送信終了とゼロ通知を先に処理。Readyでない場合は送信不能のまま解除 |
| 10  | PARK_POINTER | 空。FW 0.2.1・0.2.2のReportモードでARM直後の本文送信に限り、ボタンなしで左上への相対移動を32回通知 |

HELLOの後はsequence1から全要求（PINGを含む）を単一writerで採番する。重複・逆順・飛びを拒否する。FFFFFFFF到達前に新sessionが必要。ACKは要求command OR 80、同じsession/sequence、現行generation、payload先頭にresultを返す。成功時は後続57バイトの状態を必須にする。失敗時はresult1バイト。未要求の状態イベントはcommand F0、sequence0、payloadに57バイト状態を返す。

result: 0成功、1不正形式、2session不一致、3sequence不一致、4世代不一致、5NotReady、6NotArmed、7Busy、8通知失敗、9拒否。成功ACKはSoftDeviceの通知投入成功を示す。無線到達、相手のキー状態、文字・IME変換・本文一致の確認ではない。
FW 0.1.1のCLEAR_BONDでは、登録ファイルを削除できなければ結果10（StorageFailed）を返す。登録状態を残して手動の再試行を可能にする。
FW 0.2.1・0.2.2では、ARM成功後、最初のキーまたは解放を送る前にPARK_POINTERを1回だけ受け付ける。任意の座標やボタンの値を指定することはできない。入力レポートID 2の5バイトは、ボタンと詰め物1バイト、符号付きの相対X・Y各2バイト（論理範囲−4095～4095）。ボタンはゼロ、X・Yは−4095（`00 01 F0 01 F0`）で、これを32回通知する。各回の通知待ちは500 msで、全回の投入後にACKを返す。IDはUSB要求にもBLE通知のデータにも付けない。起動・登録・再接続・IME準備・続行では送信しない。キーボードのBootモードではマウスを送れない。

FW 0.2.0（未公開）は絶対座標(0, 0)を1回通知していたが、Windowsの受信PCでポインターが動かなかったため廃止した。アプリ1.23.1は0.2.0を拒否する。

マウス通知が未購読の場合と投入できない場合はNotReadyを返し、ARMを解除する。途中の回で投入できない場合もNotReadyを返し、残りを送らない。ポインター移動のNotReady・NotArmed・RejectedではUSB接続を保持し、本文送信を中止する。成功応答後、送信アプリは300 ms待ち、停止や宛先の変更がない場合だけ最初のキーを送信する。移動命令の再送や元の位置への復帰はしない。実際の座標やフォーカスを取得する機能はない。0.1.xにはPARK_POINTERを送らない。

FW 0.1.2は、登録を保存する前に既存の登録ファイルを削除する。USBのフレームと応答は0.1.1と同じ。

アプリの応答期限はPARK_POINTERが3秒、その他が1秒。FW 0.2.2は移動開始から2,400 msまたは各回500 msに達した時点で次の投入を止め、NotReadyを返してARMを解除する。PINGでは延長しない。0.2.1には移動全体の期限がない。USB/DTR断または正当な通信の途絶1,500msでARMを失効し解放する。DISARM/中断RELEASEで以前の非ゼロjobを破棄し、ゼロ投入成功後に停止完了ACKを返す。待機中もPINGを処理する。純粋状態機械は単一Arduino loopが所有し、BLEコールバックはハードウェア状態を渡す。BLE通知は非ブロッキングの`sd_ble_gatts_hvx`をこのloopだけから呼ぶ。
自動移動オフではPARK_POINTERと300 ms待機を省く。移動中の「停止」は応答前にDISARMを送り、未投入分を破棄する。投入済みの通知は取り消せない。移動とDISARMの両応答を処理し、本文は送信しない。その他の操作中の「停止」と、送信中にCapsLockやBLE接続の変化を検出した場合は、新しい入力要求を止め、進行中の要求には通常の応答期限を適用する。宛先と接続世代が有効であれば、応答後にRELEASE・DISARMでキー解放を試みる。宛先や世代が変わった場合の解放はFWが担う。

FWが対象コマンドに対して返すNotReady・NotArmed・Rejectedと、CLEAR_BONDに対するStorageFailedは、操作を失敗として返し、USB接続を維持する。自動再送は行わない。不正・契約外の応答、応答途絶、書込開始後の取消、InvalidFrame・WrongSession・WrongSequence・WrongGeneration・Busy・NotificationFailedではUSBを閉じる。

## 57バイト状態

| offset | size | 内容                                                                                          |
| ------ | ---- | --------------------------------------------------------------------------------------------- |
| 0      | 4    | ASCII JBI1                                                                                    |
| 4      | 1    | flags: bit0接続、1暗号化、2必要な通知購読、3suspend、4LED取得済み、5CapsLock、6登録済み、7ARM |
| 5      | 1    | Protocol Mode: 0Boot / 1Report                                                                |
| 6      | 8    | USBシリアル番号と一致する基板ID                                                               |
| 14     | 8    | BLE identity address6バイト＋address type1バイト＋0（認証情報ではない）                       |
| 22     | 32   | descriptor SHA-256                                                                            |
| 54     | 3    | 稼働FWの major / minor / patch（0.1.2なら 0 / 1 / 2）                                                    |

Readyはflags低4bitが7。登録済み・暗号化された相手1台だけで暗号化flagを立てる。CapsLockオンは非ゼロ送信とARMを禁止し、解放は許可する。未取得は画面で手動確認を求める。接続・暗号化・購読・suspend・Protocol Mode・peer変化でgenerationを更新し、旧ARMを失効する。

FW 0.2.1・0.2.2の複合HID定義の正本は`contracts/xiao-protocol-v1/descriptor.hex`。SHA-256は`C062C9EDB6843FE7D69454142AF28CC01469A314745CB4EB961E6F8AE249CE70`。先頭70バイトは内蔵BluetoothとFW 0.1.xのキーボード専用定義（SHA-256 `6E1849E6B93E3C2ED1F8361ADBE2BD63AA307DD24738C894573AC0284DA242B3`）。アプリはFWごとに対応する定義だけを受け付ける。`Test-XiaoContract.ps1`で両方を照合する。`vectors.tsv`はPython標準CRCで独立生成し、C#とC++の両方が正常5件・異常7件を読む。

## ペアリング・保存・制約

HID 1812（0.2.1・0.2.2はキーボードと相対移動マウス、0.1.xはキーボードのみ）、GAP/広告Appearance03C1、名前はscan responseへ格納する。電池測定をしないためBattery Serviceを公開しない。Just Worksの暗号化を使い、MITM認証済みとは表明しない。既存登録との再接続は許可し、未知相手と窓外の再ペアリングは拒否する。Seeed同梱Bluefruitの自動承認を抑えるため、workspace内SDKのSEC_PARAMS_REQUESTに限定したhookを追加する。ビルド時は変更前後の固定ハッシュを照合する。

鍵はSDKのbond storeにだけ保存する。独自保存するのは登録相手のidentity addressだけ。本文・キー列・鍵をログやUSB状態に出さない。設定には方式、基板IDと前回相手IDのSHA-256のみを保存する。HMAC方式の鍵設定・復旧は対象外。

実USB抜去時のドライバー応答、BLEの実到達と接続競合、受信Windowsの分類は自動検証の範囲外。現物での確認事項は`firmware/xiao-nrf52840/README.md`を参照する。
