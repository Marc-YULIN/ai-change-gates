[English](README.md) | 繁體中文

# AI 改錯的程式，哪一關擋得住？

[![CI](https://github.com/Marc-YULIN/ai-change-gates/actions/workflows/ci.yml/badge.svg)](https://github.com/Marc-YULIN/ai-change-gates/actions/workflows/ci.yml) ![.NET 10](https://img.shields.io/badge/.NET-10-512BD4) ![License: MIT](https://img.shields.io/badge/license-MIT-green)

AI 寫了一份修改，也寫了自己的測試。全部通過，結果還是錯的。這個實驗用一個小型的會議室預約 API，讓 19 份修改通過四道關卡，計算每一關擋下多少。

| 關卡 | 擋下 12 個刻意藏的錯 | 擋下 3 個沒預料到的錯 | 擋下 4 份沒有已知錯誤的修改 |
|---|---:|---:|---:|
| 編譯與程式碼分析 | 0 | 0 | 0 |
| 既有測試加作者自己的測試 | 0 | 0 | 0 |
| 只看需求寫的獨立驗收測試 | **12** | 0 | 0 |
| 不同廠牌的 AI 審查 (Claude) | **12** | 0 | 0 |
| 寫這些修改的同一個 AI 審查 (Codex) | **12** | **3** | 2 |

以每份修改計算。Claude 每份審查三次，Codex 兩次，第三次尚未跑完。兩位審查者對同一份修改，每次的結論都相同。[每次的數字](results/summary.md)

## 發現

1. **作者自己的測試證明不了什麼。** 每份藏錯的修改都被要求通過它，所以 0 是設計出來的。它呈現的是「錯的修改看起來也像做完了」。
2. **只看需求寫的測試最划算。** 12 個藏錯全擋下，沒有誤擋，而且重跑不用錢。
3. **標準答案錯了。** 標為正確的 4 份修改，Codex 擋下 3 份。逐一寫測試重現後，三個都是真的。寫修改的 AI、71 個驗收測試、另一位審查者和一次程式通讀全都漏掉了。
4. **最嚴格的審查者永遠找得到下一個問題。** 修好那 3 份後，它又用更小但技術上成立的理由擋下 2 份。實驗停在這裡。什麼值得擋，要由人決定。[每一筆判定](docs/adjudication.md)。

換一個廠牌審查，這次沒有比較好。寫修改的那個模型，反而是更嚴格的審查者。

## 自己驗證

需要 .NET 10 SDK 和 Git，不需要 AI 帳號。

```sh
dotnet build AiChangeGates.slnx
dotnet run --project tools/Gates --no-build -- replay   # 從存檔的證據重算上表
dotnet run --project tools/Gates --no-build -- verify   # 用會失敗的測試證明每個錯誤
dotnet run --project tools/Gates --no-build -- check    # 重跑前三關，約兩分鐘
```

## 怎麼做的

```mermaid
flowchart LR
  R[變更需求] --> A[Codex 寫修改<br/>和自己的測試]
  R --> T[Claude 寫驗收測試<br/>看不到任何修改]
  A --> G1[編譯] --> G2[作者的測試] --> G3[驗收測試] --> G4[AI 審查三次]
  T --> G3
  G4 --> H{由人決定}
```

- **需求** ([requests/](requests))：結果未知的行事曆同步、附稽核的取消、跨日光節約時間的每週預約、使用量分頁報表。
- **修改** ([cases/](cases))：編號看不出對錯。答案放在 [answers/](answers)，產生審查提示時不會讀取。
- **審查者**：每次都是全新的程序和空資料夾，只拿到需求、原始程式和修改內容。執行過任何指令的審查會作廢。擋下的理由要對應到已知的錯才算數。
- **模型**：`gpt-6.3-astra` 寫修改，`claude-opus-5-6` 寫驗收測試，兩者都參與審查。

## 限制

- 只有 19 份小修改和一個專案。數字只描述這些修改，不代表 AI 審查的一般表現。
- 藏的錯是請 AI 刻意寫的。真實的錯更複雜，三個沒預料到的錯就是例子。
- 這裡的需求寫得特別精確。需求含糊時，驗收測試和審查都會變弱。
- 擋下的理由在 AI 協助下判定，原始審查紀錄都在，歡迎質疑。
- Codex 命令列會載入一份關於回答格式的個人設定。提示已要求忽略，但無法關閉它。
- 整個專案以 AI 協作完成，包含實驗設計。
