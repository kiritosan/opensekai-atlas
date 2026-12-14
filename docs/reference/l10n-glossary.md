# 多语言术语表

> 目的：规定界面文案译成各语言时的固定译法，以及所有语言都保留英文的词。翻译工作流把这里的内容交给模型，并按这张表机械检查译文。
> 适用读者：维护翻译工作流的人（含 AI 助手）。
> 前置条件：读过[多语言支持计划](../plans/localization.md)和[翻译工作流](../operations/l10n-translation-workflow.md)。
> 最后更新：2026-12-12

## 用法

- `Tools/l10n-translate.ps1` 读取下面三张表。改表头或把表拆开会让脚本读不到，只增删行、改单元格。
- **统一写法**：原文出现左列的写法时，所有语言的译文都必须写成右列，大小写也一样。脚本逐条检查，没写对的进入裁决。「例外」列用反引号列出含这个写法、但意思不同的更长的词，原文里的这些词不算命中。
- **不翻译**：这些英文在所有语言里原样保留。
- **固定译法**：中文术语在各语言里的固定译法。空单元格表示还没定，先跑 `-Glossary` 把空格补上（见[翻译工作流](../operations/l10n-translation-workflow.md#术语先行)）。译文需要变格、变复数时可以变形，但不能换词。
- 中文写法本身的规定在[术语表](glossary.md#玩家可见术语)，两边冲突时先改中文。

## 统一写法

判定文字和结算特效在游戏里画的是大写英文，所有语言的说明文字都和画面一致。

| 原文写法 | 所有语言写成 | 说明 | 例外 |
| --- | --- | --- | --- |
| 全 Perfect | ALL PERFECT | 也包括「全P」「全 PERFECT」 |  |
| 全连 | FULL COMBO | 包括成就名里的「全连」，例如「全连达人」 |  |
| Perfect | PERFECT | 判定名，任何大小写的原文都写成大写 |  |
| Great | GREAT | 同上 |  |
| Good | GOOD | 同上 |  |
| Bad | BAD | 同上 |  |
| Miss | MISS | 同上 |  |
| 星尘 | STARDUST | 个人评级（Ranking Score 的档位） |  |
| 新星 | NOVA | 同上 |  |
| 流星 | METEOR | 同上 |  |
| 银河 | GALAXY | 同上 | `银河唱片`（商店头像名，照常翻译） |
| 星海 | STARFIELD | 同上 |  |
| 天穹 | ZENITH | 同上 |  |
| 寰宇 | COSMOS | 同上 |  |

## 不翻译

原文里出现时原样照抄，大小写不变：

- 判定与偏移：`PERFECT`、`GREAT`、`GOOD`、`BAD`、`MISS`、`FAST`、`LATE`、`CRITICAL`
- 成绩徽记：`FULL COMBO`、`ALL PERFECT`、`FC`、`AP`、`AUTO`、`COMBO`、`SCORE`、`RANKING SCORE`
- 状态印章：`CLEAR`、`FAILED`、`RETIRED`、`PASSED`、`INCOMPLETE`、`PAUSED`、`RANKED`
- 难度名：`EASY`、`NORMAL`、`HARD`、`EXPERT`、`MASTER`、`APPEND`
- 资格与榜单：`Ranked`、`Unranked`、`Ranking Score`、`Best 30`
- 专有名词：`Sonolus`、`Next SEKAI`、`Next RUSH`、`NextRUSH+`、`Open Sekai`、`Open Sekai Atlas`、`GitHub`
- 服务器类型：`SONOLUS`、`WEB`
- 等级前缀：`Lv.`

## 固定译法

| 中文 | 说明 | en | ja | zh-Hant | ko | es | pt-BR | fr | de | it | ru | id | vi |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| 谱面 | 玩家选择、游玩的对象（Sonolus 的 level） | Chart | 譜面 | 譜面 | 채보 | Chart | Chart | Partition | Chart | Chart | Чарт | Chart | Chart |
| 曲包 | 含谱面、音乐和元数据的文件夹或压缩包 | Package | 楽曲パック | 曲包 | 곡 패키지 | Paquete | Pacote | Pack de morceaux | Songpaket | Pacchetto | Пакет | Paket Lagu | Gói bài hát |
| 曲库 | 本机保存的谱面集合，首页入口之一 | Library | ライブラリ | 曲庫 | 라이브러리 | Biblioteca | Biblioteca | Bibliothèque | Bibliothek | Libreria | Библиотека | Pustaka | Thư viện |
| 服务器 | 可浏览和下载谱面的 Sonolus 服务器或网页下载站 | Server | サーバー | 伺服器 | 서버 | Servidor | Servidor | Serveur | Server | Server | Сервер | Server | Máy chủ |
| 打歌 | 玩一局的口语说法，如「返回打歌」 | Play | プレイ | 打歌 | 플레이 | Jugar | Jogar | Jouer | Spielen | Gioca | Играть | Main | Chơi |
| 游玩 | 开始一局的按钮 | Play | プレイ | 遊玩 | 플레이 | Jugar | Jogar | Jouer | Spielen | Gioca | Играть | Main | Chơi |
| 临时游玩 | 未下载的服务器谱面直接开打 | Play Now | そのままプレイ | 臨時遊玩 | 바로 플레이 | Jugar ahora | Jogar agora | Jouer directement | Sofort spielen | Gioca subito | Играть сразу | Main Langsung | Chơi ngay |
| 自动演奏 | 系统自动打完整张谱面的模式 | Autoplay | オートプレイ | 自動演奏 | 오토 플레이 | Autoplay | Autoplay | Jeu automatique | Autoplay | Autoplay | Автоигра | Main Otomatis | Tự động chơi |
| 手动演奏 | 玩家自己打的模式 | Manual Play | 手動プレイ | 手動演奏 | 수동 플레이 | Juego manual | Jogo manual | Jeu manuel | Manuelles Spiel | Gioco manuale | Ручная игра | Main Manual | Chơi thủ công |
| 试听 | 播放一段音乐或音效 | Preview | 試聴 | 試聽 | 미리 듣기 | Escuchar | Ouvir | Écouter | Anhören | Anteprima | Прослушать | Pratinjau | Nghe thử |
| 导入 | 从本地文件添加曲包或资源包 | Import | インポート | 匯入 | 가져오기 | Importar | Importar | Importer | Importieren | Importa | Импорт | Impor | Nhập |
| 导出 | 把曲包或档案存成文件 | Export | エクスポート | 匯出 | 내보내기 | Exportar | Exportar | Exporter | Exportieren | Esporta | Экспорт | Ekspor | Xuất |
| 资源包 | 可安装的外观与音效资源 | Resource Pack | リソースパック | 資源包 | 리소스 팩 | Paquete de recursos | Pacote de recursos | Pack de ressources | Ressourcenpaket | Pacchetto risorse | Набор ресурсов | Paket Aset | Gói tài nguyên |
| 音符皮肤 | 只涉及音符外观的资源类别 | Note Skin | ノーツスキン | 音符造型 | 노트 스킨 | Skin de notas | Skin de notas | Skin de notes | Noten-Skin | Skin delle note | Скин нот | Skin Not | Skin nốt |
| 整合包 | 一键套用的跨类别资源配置 | Bundle | 統合パック | 整合包 | 번들 | Pack completo | Conjunto | Pack complet | Bundle | Bundle | Сборка | Bundel | Gói tổng hợp |
| 资源组 | 某个类别下可单独启用的一组素材 | Resource Set | 素材セット | 資源組 | 리소스 세트 | Grupo de recursos | Grupo de recursos | Lot de ressources | Ressourcenset | Set di risorse | Группа ресурсов | Set Aset | Bộ tài nguyên |
| 混搭 | 按类别组合不同资源包的页面 | Mix & Match | 組み合わせ | 混搭 | 믹스 앤 매치 | Combinar | Combinar | Combinaison | Mix & Match | Mix & Match | Микс | Padu Padan | Phối ghép |
| 判定 | 单次击打的结果 | Judgment | 判定 | 判定 | 판정 | Juicio | Julgamento | Jugement | Trefferwertung | Giudizio | Оценка попадания | Penilaian | Đánh giá |
| 判定延迟 | 设置项：判定时间的偏移 | Judgment Offset | 判定タイミング | 判定延遲 | 판정 오프셋 | Desfase de juicio | Offset de julgamento | Décalage du jugement | Trefferversatz | Offset giudizio | Смещение нажатий | Offset Penilaian | Độ lệch đánh giá |
| 音频延迟 | 设置项：背景音乐的偏移 | Audio Offset | BGMタイミング | 音訊延遲 | 오디오 오프셋 | Desfase de audio | Offset de áudio | Décalage audio | Audioversatz | Offset audio | Смещение звука | Offset Audio | Độ lệch âm thanh |
| 画面延迟 | 设置项：音符画面的偏移 | Visual Offset | 表示タイミング | 畫面延遲 | 화면 오프셋 | Desfase visual | Offset visual | Décalage visuel | Bildversatz | Offset video | Смещение изображения | Offset Visual | Độ lệch hình ảnh |
| 流速 | 设置项：音符下落速度 | Scroll Speed | ノーツ速度 | 流速 | 노트 속도 | Velocidad de notas | Velocidade das notas | Vitesse de défilement | Scroll-Tempo | Velocità note | Скорость нот | Kecepatan Not | Tốc độ nốt |
| 划键 | 需要划动的音符 | Flick Note | フリック | 滑鍵 | 플릭 노트 | Nota flick | Nota flick | Note flick | Flick-Note | Nota flick | Флик-нота | Not Flick | Nốt vuốt |
| 长条 | 需要按住的音符 | Hold Note | ロングノーツ | 長條 | 롱 노트 | Nota larga | Nota longa | Note longue | Hold-Note | Nota lunga | Длинная нота | Not Tahan | Nốt giữ |
| 同时线 | 连接同时击打的音符的辅助线 | Simultaneous Line | 同時押し線 | 同時線 | 동시치기 선 | Línea simultánea | Linha simultânea | Ligne simultanée | Synchronlinie | Linea simultanea | Линия синхронных нот | Garis Serentak | Vạch đồng thời |
| 连击 | 连续不断的击打数 | Combo | コンボ | 連擊 | 콤보 | Combo | Combo | Combo | Combo | Combo | Комбо | Combo | Combo |
| 最大连击 | 一局中最长的连击 | Max Combo | 最大コンボ | 最大連擊 | 최대 콤보 | Combo máximo | Combo máximo | Combo max | Max. Combo | Combo massima | Макс. комбо | Combo Maks | Combo tối đa |
| 断连 | 连击中断 | Combo Break | コンボ切れ | 斷連 | 콤보 끊김 | Ruptura de combo | Quebra de combo | Rupture de combo | Combo-Abbruch | Interruzione combo | Обрыв комбо | Combo Putus | Đứt combo |
| 总键数 | 谱面里计分判定的数量 | Total Notes | 総ノーツ数 | 總鍵數 | 총 노트 수 | Total de notas | Total de notas | Total de notes | Notenanzahl | Note totali | Всего нот | Total Not | Tổng số nốt |
| 生命值 | 本局或段位的剩余生命 | Life | ライフ | 生命值 | 라이프 | Vida | Vida | Vie | Leben | Vita | Жизнь | Nyawa | Sinh lực |
| 通关 | 单曲手动演奏成功 | Clear | クリア | 通關 | 클리어 | Completar | Concluir | Réussite | Geschafft | Completamento | Прохождение | Clear | Hoàn thành |
| 通过段位 | 打完段位全部曲目时生命值大于 0。单曲演奏成功用「通关」，两者不混用 | Pass | 合格 | 通過 | 통과 | Superado | Aprovado | Réussi | Bestanden | Superato | Пройден | Lulus | Đạt |
| 中途退出 | 中途主动离开一局 | Quit | リタイア | 中途退出 | 중도 종료 | Abandonar | Abandonar | Abandonner | Abbrechen | Abbandona | Выйти | Keluar | Thoát |
| 重试 | 从头再打同一张谱面（按钮、成就说明、即时重试模式）。报错里泛指「再试一次」的「请重试」「稍后重试」不用这个词，照常译成 Try again、もう一度お試しください等 | Retry | リトライ | 重試 | 재시도 | Reintentar | Tentar de novo | Réessayer | Wiederholen | Riprova | Повторить | Coba Lagi | Thử lại |
| 分数 | 本局成绩 | Score | スコア | 分數 | 점수 | Puntuación | Pontuação | Score | Punktzahl | Punteggio | Счёт | Skor | Điểm |
| 成绩评级 | 按分数判定的档位（S、A 等） | Grade | スコアランク | 成績評級 | 등급 | Calificación | Classificação | Rang | Rang | Valutazione | Ранг | Grade | Xếp loại |
| 积分 | 符合条件的成绩获得的榜单积分 | Ranking Points | ポイント | 積分 | 랭킹 포인트 | Puntos de ranking | Pontos de ranking | Points de classement | Ranglistenpunkte | Punti classifica | Очки рейтинга | Poin Peringkat | Điểm xếp hạng |
| 个人评级 | 由 Ranking Score 决定的档位 | Player Rank | プレイヤーランク | 個人評級 | 플레이어 랭크 | Rango de jugador | Rank do jogador | Rang de joueur | Spielerrang | Rango giocatore | Ранг игрока | Peringkat Pemain | Hạng người chơi |
| 评级徽章 | 个人评级对应的图案 | Rank Badge | ランクバッジ | 評級徽章 | 랭크 배지 | Insignia de rango | Emblema de rank | Badge de rang | Rangabzeichen | Distintivo di rango | Значок ранга | Lencana Peringkat | Huy hiệu hạng |
| 难度 | EASY 到 APPEND 的难度类别 | Difficulty | 難易度 | 難度 | 난이도 | Dificultad | Dificuldade | Difficulté | Schwierigkeit | Difficoltà | Сложность | Kesulitan | Độ khó |
| 等级 | 难度的数值，如 Lv.30；段位牌的 I–X、α–ω 叫「级别」 | Level | レベル | 等級 | 레벨 | Nivel | Nível | Niveau | Level | Livello | Уровень | Level | Cấp độ |
| 级别 | 段位牌的档次，I–X 或 α–ω，不是难度，也不是成绩评级 | Tier | 段階 | 級別 | 단계 | Grado | Grau | Échelon | Stufe | Grado | Ступень | Tingkat | Bậc |
| 谱面作者 | 制作谱面的人 | Chart Author | 譜面制作者 | 譜面作者 | 채보 제작자 | Autor del chart | Autor do chart | Auteur de la partition | Chart-Ersteller | Autore della chart | Автор чарта | Pembuat Chart | Tác giả chart |
| 段位 | 一套依次演奏的曲目和挑战规则 | Course | 段位 | 段位 | 코스 | Curso | Curso | Parcours | Kurs | Percorso | Курс | Course | Course |
| 段位挑战 | 一次段位尝试 | Course Challenge | 段位挑戦 | 段位挑戰 | 코스 도전 | Desafío de curso | Desafio de curso | Défi de parcours | Kursversuch | Sfida del percorso | Испытание курса | Tantangan Course | Thử thách course |
| 段位牌 | 首次通过段位取得的奖牌 | Course Medal | 段位メダル | 段位牌 | 코스 메달 | Medalla de curso | Medalha de curso | Médaille de parcours | Kursmedaille | Medaglia del percorso | Медаль курса | Medali Course | Huy chương course |
| 奖牌 | 可佩戴的收藏 | Medal | メダル | 獎牌 | 메달 | Medalla | Medalha | Médaille | Medaille | Medaglia | Медаль | Medali | Huy chương |
| 佩戴 | 把奖牌戴在个人信息上 | Equip | 装着 | 配戴 | 장착 | Equipar | Equipar | Équiper | Anlegen | Equipaggia | Надеть | Pasang | Trang bị |
| 成就 | 达成条件后解锁的项目 | Achievement | 実績 | 成就 | 업적 | Logro | Conquista | Succès | Erfolg | Obiettivo | Достижение | Pencapaian | Thành tựu |
| 解锁 | 领取已达成的成就 | Unlock | 解除 | 解鎖 | 해금 | Desbloquear | Desbloquear | Débloquer | Freischalten | Sblocca | Разблокировать | Buka | Mở khóa |
| 剪辑 | 保存的谱面片段与练习配置 | Clip | クリップ | 剪輯 | 클립 | Clip | Clipe | Clip | Clip | Clip | Клип | Klip | Clip |
| 片段 | 选取的时间范围 | Segment | 区間 | 片段 | 구간 | Segmento | Trecho | Segment | Abschnitt | Segmento | Фрагмент | Segmen | Đoạn |
| 练习序列 | 练习的倍速和重复次数 | Practice Sequence | 練習パターン | 練習序列 | 연습 시퀀스 | Secuencia de práctica | Sequência de treino | Séquence d’entraînement | Übungsfolge | Sequenza di allenamento | Программа тренировки | Urutan Latihan | Chuỗi luyện tập |
| 练习模板 | 可复用的练习序列 | Practice Preset | 練習プリセット | 練習範本 | 연습 프리셋 | Plantilla de práctica | Modelo de treino | Modèle d’entraînement | Übungsvorlage | Preset di allenamento | Шаблон тренировки | Preset Latihan | Mẫu luyện tập |
| 金币 | 打歌得到的货币 | Coin | コイン | 金幣 | 코인 | Moneda | Moeda | Pièce | Münze | Moneta | Монета | Koin | Xu |
| 兑换 | 花金币获得商品 | Buy | 交換 | 兌換 | 교환 | Canjear | Resgatar | Acheter | Kaufen | Acquista | Купить | Tukar | Đổi |
| 商店 | 兑换头像、主题和动态背景的页面 | Shop | ショップ | 商店 | 상점 | Tienda | Loja | Boutique | Shop | Negozio | Магазин | Toko | Cửa hàng |
| 头像 | 玩家资料上的图像 | Avatar | アイコン | 頭像 | 아바타 | Avatar | Avatar | Avatar | Avatar | Avatar | Аватар | Avatar | Ảnh đại diện |
| 主题 | 界面配色与卡片形状 | Theme | テーマ | 主題 | 테마 | Tema | Tema | Thème | Design | Tema | Тема | Tema | Chủ đề |
| 动态背景 | 打歌时的动态背景 | Animated Background | 動く背景 | 動態背景 | 애니메이션 배경 | Fondo animado | Fundo animado | Fond animé | Animierter Hintergrund | Sfondo animato | Анимированный фон | Latar Animasi | Nền động |
| 个人信息 | 玩家资料、Best 30 和历史的页面 | Profile | プロフィール | 個人資料 | 프로필 | Perfil | Perfil | Profil | Profil | Profilo | Профиль | Profil | Hồ sơ |
| 本机档案 | 设备上保存的资料和记录 | Local Data | ローカルデータ | 本機資料 | 로컬 데이터 | Datos locales | Dados locais | Données locales | Lokale Daten | Dati locali | Локальные данные | Data Lokal | Dữ liệu cục bộ |
| 设置 | 设置页 | Settings | 設定 | 設定 | 설정 | Ajustes | Configurações | Paramètres | Einstellungen | Impostazioni | Настройки | Pengaturan | Cài đặt |
