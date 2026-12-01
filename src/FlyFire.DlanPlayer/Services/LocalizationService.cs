using System.Globalization;
using System.Windows;

namespace FlyFire.DlanPlayer.Services;

/// <summary>
/// 集中式界面本地化：所有语言的同一文案放在一个数组里，顺序与 LanguageCodes 一致。
/// 静态文案注入 Application.Resources 供 XAML DynamicResource 使用；动态文案由 Get(key,args) 格式化。
/// </summary>
public sealed class LocalizationService : ILocalizationService
{
    // 顺序必须与每条文案数组一致
    private static readonly string[] LanguageCodes =
        ["zh-CN", "en", "de", "fr", "es", "ar", "ja", "ko", "zh-TW"];

    private static readonly string[] DisplayNames =
        ["简体中文", "English", "Deutsch", "Français", "Español", "العربية", "日本語", "한국어", "繁體中文"];

    private static readonly Dictionary<string, string[]> Texts = new()
    {
        // —— 通用 / 窗口 ——
        ["AppTitle"] = ["FlyFire 飞火 DLAN 播放器", "FlyFire DLAN Player", "FlyFire DLAN Player", "FlyFire DLAN Player", "FlyFire DLAN Player", "FlyFire مشغل DLAN", "FlyFire DLAN プレーヤー", "FlyFire DLAN 플레이어", "FlyFire 飛火 DLAN 播放器"],
        ["Play"] = ["播放", "Play", "Wiedergabe", "Lecture", "Reproducir", "تشغيل", "再生", "재생", "播放"],
        ["PlayPause"] = ["播放/暂停", "Play/Pause", "Wiedergabe/Pause", "Lecture/Pause", "Reproducir/Pausa", "تشغيل/إيقاف", "再生/一時停止", "재생/일시정지", "播放/暫停"],
        ["Stop"] = ["停止", "Stop", "Stopp", "Arrêter", "Detener", "إيقاف", "停止", "정지", "停止"],
        ["Prev"] = ["上一个", "Previous", "Zurück", "Précédent", "Anterior", "السابق", "前へ", "이전", "上一個"],
        ["Next"] = ["下一个", "Next", "Weiter", "Suivant", "Siguiente", "التالي", "次へ", "다음", "下一個"],
        ["Fullscreen"] = ["全屏", "Fullscreen", "Vollbild", "Plein écran", "Pantalla completa", "ملء الشاشة", "全画面", "전체 화면", "全螢幕"],
        ["Volume"] = ["音量", "Volume", "Lautstärke", "Volume", "Volumen", "مستوى الصوت", "音量", "볼륨", "音量"],
        ["Settings"] = ["设置", "Settings", "Einstellungen", "Paramètres", "Ajustes", "الإعدادات", "設定", "설정", "設定"],
        ["Help"] = ["帮助", "Help", "Hilfe", "Aide", "Ayuda", "مساعدة", "ヘルプ", "도움말", "說明"],
        ["Theme"] = ["主题", "Theme", "Design", "Thème", "Tema", "المظهر", "テーマ", "테마", "主題"],
        ["About"] = ["关于", "About", "Über", "À propos", "Acerca de", "حول", "バージョン情報", "정보", "關於"],
        ["HelpManual"] = ["使用说明书", "User Manual", "Handbuch", "Guide d'utilisation", "Manual de uso", "دليل المستخدم", "使用説明書", "사용 설명서", "使用說明書"],
        ["Close"] = ["关闭", "Close", "Schließen", "Fermer", "Cerrar", "إغلاق", "閉じる", "닫기", "關閉"],

        // —— 工具栏 / 地址栏 ——
        ["OpenLocalFile"] = ["打开本地文件", "Open Local File", "Lokale Datei öffnen", "Ouvrir un fichier local", "Abrir archivo local", "فتح ملف محلي", "ローカルファイルを開く", "로컬 파일 열기", "開啟本機檔案"],
        ["RefreshDevices"] = ["刷新设备", "Refresh Devices", "Geräte aktualisieren", "Actualizar dispositivos", "Actualizar dispositivos", "تحديث الأجهزة", "デバイスを更新", "장치 새로 고침", "重新整理裝置"],
        ["AddToPlaylist"] = ["加入列表", "Add to List", "Zur Liste hinzufügen", "Ajouter à la liste", "Añadir a la lista", "إضافة إلى القائمة", "リストに追加", "목록에 추가", "加入清單"],
        ["Playlist"] = ["播放列表", "Playlist", "Wiedergabeliste", "Liste de lecture", "Lista de reproducción", "قائمة التشغيل", "プレイリスト", "재생 목록", "播放清單"],
        ["Address"] = ["地址", "Address", "Adresse", "Adresse", "Dirección", "العنوان", "アドレス", "주소", "位址"],

        // —— 左栏设备 ——
        ["LanDevices"] = ["局域网设备", "LAN Devices", "LAN-Geräte", "Appareils LAN", "Dispositivos LAN", "أجهزة الشبكة", "LAN デバイス", "LAN 장치", "區域網路裝置"],
        ["ShowAllDevices"] = ["显示全部设备（{0} 台）", "Show all devices ({0})", "Alle Geräte anzeigen ({0})", "Afficher tous les appareils ({0})", "Mostrar todos los dispositivos ({0})", "إظهار جميع الأجهزة ({0})", "すべてのデバイスを表示（{0}）", "모든 장치 표시 ({0})", "顯示所有裝置（{0} 台）"],
        ["HideNoShare"] = ["收起无共享设备", "Hide devices without shares", "Geräte ohne Freigaben ausblenden", "Masquer les appareils sans partage", "Ocultar dispositivos sin recursos", "إخفاء الأجهزة без المشاركة", "共有なしデバイスを隠す", "공유 없는 장치 숨기기", "收起無共享裝置"],
        ["EmptyDeviceAuto"] = ["未发现设备，请检查网络或设备共享服务", "No devices found. Check your network or device sharing services.", "Keine Geräte gefunden. Prüfen Sie Netzwerk oder Freigaben.", "Aucun appareil détecté. Vérifiez le réseau ou les partages.", "No se encontraron dispositivos. Revise la red o los recursos compartidos.", "لم يتم العثور على أجهزة. تحقق من الشبكة أو خدمات المشاركة.", "デバイスが見つかりません。ネットワークや共有設定を確認してください。", "장치를 찾을 수 없습니다. 네트워크 또는 공유 서비스를 확인하세요.", "未發現裝置，請檢查網路或裝置共享服務"],
        ["EmptyDeviceFiltered"] = ["未发现可浏览共享的设备\n点下方按钮查看全部设备", "No devices with browsable shares\nClick below to show all devices", "Keine Geräte mit durchsuchbaren Freigaben\nUnten klicken, um alle anzuzeigen", "Aucun appareil avec partages consultables\nCliquez ci-dessous pour tout afficher", "No hay dispositivos con recursos explorables\nHaga clic abajo para ver todos", "لا توجد أجهزة بمشاركة قابلة للتصفح\nانقر أدناه لعرض الكل", "参照可能な共有のあるデバイスがいません\n下のボタンですべて表示", "탐색 가능한 공유 장치가 없습니다\n아래를 눌러 모두 보기", "未發現可瀏覽共享的裝置\n點下方按鈕查看全部裝置"],
        ["DeviceStatusNoShare"] = ["发现 {0} 台设备，均未提供共享服务（灰色不可选）", "Found {0} devices, none offer sharing (grayed out)", "{0} Geräte gefunden, keine mit Freigaben (ausgegraut)", "{0} appareils détectés, aucun partage (grisés)", "Se encontraron {0} dispositivos, ninguno comparte (atenuados)", "تم العثور على {0} أجهزة، لا تقدم مشاركة (باهتة)", "{0} 台のデバイス検出、共有なし（灰色で選択不可）", "{0}대 검색, 공유 없음 (회색·선택 불가)", "發現 {0} 台裝置，均未提供共享服務（灰色不可選）"],
        ["DeviceStatusHidden"] = ["发现 {0} 台设备（{1} 台可浏览共享，{2} 台已隐藏）", "Found {0} devices ({1} with shares, {2} hidden)", "{0} Geräte gefunden ({1} mit Freigaben, {2} ausgeblendet)", "{0} appareils ({1} avec partages, {2} masqués)", "{0} dispositivos ({1} con recursos, {2} ocultos)", "تم العثور على {0} أجهزة ({1} بمشاركة، {2} مخفية)", "{0} 台検出（{1} 台共有可、{2} 台非表示）", "{0}대 ({1}대 공유 가능, {2}대 숨김)", "發現 {0} 台裝置（{1} 台可瀏覽共享，{2} 台已隱藏）"],
        ["DeviceStatusPlain"] = ["发现 {0} 台设备（{1} 台可浏览共享）", "Found {0} devices ({1} with shares)", "{0} Geräte gefunden ({1} mit Freigaben)", "{0} appareils détectés ({1} avec partages)", "{0} dispositivos ({1} con recursos)", "تم العثور على {0} أجهزة ({1} بمشاركة)", "{0} 台検出（{1} 台共有可）", "{0}대 검색 ({1}대 공유 가능)", "發現 {0} 台裝置（{1} 台可瀏覽共享）"],

        // —— 中间：下载 / 浏览 / 播放 ——
        ["PreparingRuntime"] = ["正在准备播放组件", "Preparing playback components", "Wiedergabekomponenten werden vorbereitet", "Préparation des composants de lecture", "Preparando componentes de reproducción", "جارٍ تحميل مكونات التشغيل", "再生コンポーネントを準備中", "재생 구성 요소 준비 중", "正在準備播放元件"],
        ["DownloadHint"] = ["首次使用需下载 libVLC 运行时（内含 FFmpeg 解码），用于播放本地与网络媒体。下载完成后自动进入主界面。", "First launch downloads the libVLC runtime (with FFmpeg) for local and network playback. The main UI opens automatically when done.", "Beim ersten Start wird die libVLC-Laufzeit (mit FFmpeg) heruntergeladen. Danach öffnet sich die Oberfläche automatisch.", "Au premier lancement, le runtime libVLC (avec FFmpeg) est téléchargé. L'interface s'ouvre automatiquement ensuite.", "El primer inicio descarga el entorno libVLC (con FFmpeg). La interfaz se abre automáticamente al terminar.", "عند التشغيل الأول يتم تنزيل وقت تشغيل libVLC (مع FFmpeg). تفتح الواجهة تلقائياً عند الاكتمال.", "初回起動時に libVLC ランタイム（FFmpeg 内蔵）をダウンロードします。完了後、自動でメイン画面に進みます。", "첫 실행 시 libVLC 런타임(FFmpeg 포함)을 다운로드합니다. 완료 후 자동으로 메인 화면이 열립니다.", "首次使用需下載 libVLC 執行環境（內含 FFmpeg 解碼），完成後自動進入主畫面。"],
        ["LibVlcRuntime"] = ["libVLC 运行时", "libVLC Runtime", "libVLC-Laufzeit", "Runtime libVLC", "Entorno libVLC", "وقت تشغيل libVLC", "libVLC ランタイム", "libVLC 런타임", "libVLC 執行環境"],
        ["Retry"] = ["重试", "Retry", "Erneut versuchen", "Réessayer", "Reintentar", "إعادة المحاولة", "再試行", "다시 시도", "重試"],
        ["DownloadFooter"] = ["下载中请保持联网 · 失败可重试 · 完成后自动校验完整性", "Stay online while downloading · Retry on failure · Integrity is verified automatically", "Während des Downloads online bleiben · Bei Fehler erneut versuchen · Integrität wird geprüft", "Restez en ligne · Réessayez en cas d'échec · Intégrité vérifiée automatiquement", "Manténgase en línea · Reintente si falla · Integridad verificada automáticamente", "ابقَ متصلاً · أعد المحاولة عند الفشل · يتم التحقق من السلامة تلقائياً", "ダウンロード中はオンラインを維持 · 失敗時は再試行 · 完了後に完全性を自動検証", "다운로드 중 연결 유지 · 실패 시 재시도 · 완료 후 자동 무결성 검증", "下載中請保持連線 · 失敗可重試 · 完成後自動校驗完整性"],
        ["WaitingDownload"] = ["等待下载", "Waiting to download", "Warten auf Download", "En attente du téléchargement", "Esperando descarga", "في انتظار التنزيل", "ダウンロード待機中", "다운로드 대기 중", "等待下載"],
        ["GoParent"] = ["← 上级", "← Up", "← Zurück", "← Parent", "← Arriba", "← الأعلى", "← 親", "← 상위", "← 上層"],
        ["ReturnToPlayback"] = ["▶ 返回播放", "▶ Back to playback", "▶ Zur Wiedergabe", "▶ Retour à la lecture", "▶ Volver a reproducir", "▶ العودة للتشغيل", "▶ 再生に戻る", "▶ 재생으로 돌아가기", "▶ 返回播放"],
        ["EmptyShareHint"] = ["该目录没有可浏览的共享内容", "No browsable content in this folder", "Keine durchsuchbaren Inhalte in diesem Ordner", "Aucun contenu consultable dans ce dossier", "No hay contenido explorable en esta carpeta", "لا يوجد محتوى قابل للتصفح في هذا المجلد", "このフォルダーに参照可能な共有はありません", "이 폴더에 탐색 가능한 공유가 없습니다", "該目錄沒有可瀏覽的共享內容"],
        ["Cover"] = ["封面", "Cover", "Titelbild", "Pochette", "Portada", "الغلاف", "カバー", "표지", "封面"],
        ["NoPlayableAddress"] = ["该媒体没有可直接播放的地址", "This media has no directly playable address", "Dieses Medium hat keine direkt abspielbare Adresse", "Ce média n'a pas d'adresse directement lisible", "Este medio no tiene una dirección reproducible directa", "هذا الوسيط ليس له عنوان قابل للتشغيل مباشرة", "このメディアには直接再生できるアドレスがありません", "이 미디어에는 직접 재생 가능한 주소가 없습니다", "該媒體沒有可直接播放的位址"],
        ["PlaybackHint"] = ["单击暂停/继续 · 双击全屏 · Esc 还原", "Click to pause/resume · Double-click for fullscreen · Esc to restore", "Klick: Pause/Fortsetzen · Doppelklick: Vollbild · Esc: Zurück", "Clic : pause/reprise · Double-clic : plein écran · Échap : restaurer", "Clic: pausa/reanudar · Doble clic: pantalla completa · Esc: restaurar", "انقر للإيقاف/الاستئناف · انقر مرتين لملء الشاشة · Esc للعودة", "クリックで一時停止/再開 · ダブルクリックで全画面 · Esc で戻る", "클릭: 일시정지/재개 · 더블클릭: 전체화면 · Esc: 복원", "單擊暫停/繼續 · 雙擊全屏 · Esc 還原"],

        // —— 右栏 ——
        ["SharedContent"] = ["共享内容", "Shared Content", "Freigaben", "Contenus partagés", "Contenidos compartidos", "المحتوى المشترك", "共有コンテンツ", "공유 콘텐츠", "共享內容"],
        ["ClearPlaylist"] = ["清空", "Clear", "Leeren", "Effacer", "Vaciar", "مسح", "クリア", "비우기", "清空"],
        ["ConfirmClear"] = ["确认清空？", "Confirm clear?", "Wirklich leeren?", "Confirmer la suppression ?", "¿Confirmar vaciado?", "تأكيد المسح؟", "クリアしますか？", "비우기 확인?", "確認清空？"],
        ["ClearPlaylistTip"] = ["清空播放列表（需二次确认，增删自动保存）", "Clear playlist (confirm twice; changes auto-saved)", "Wiedergabeliste leeren (zweimal bestätigen, automatisch gespeichert)", "Vider la liste (double confirmation, enregistrement automatique)", "Vaciar lista (doble confirmación, guardado automático)", "مسح قائمة التشغيل (تأكيد مرتين، حفظ تلقائي)", "プレイリストをクリア（二段確認、自動保存）", "재생 목록 비우기 (두 번 확인, 자동 저장)", "清空播放清單（需二次確認，增刪自動儲存）"],
        ["AutoSave"] = ["自动保存 · {0} 项", "Auto-saved · {0} items", "Automatisch gespeichert · {0} Einträge", "Enregistré auto · {0} éléments", "Guardado auto · {0} elementos", "حفظ تلقائي · {0} عناصر", "自動保存 · {0} 件", "자동 저장 · {0}개", "自動儲存 · {0} 項"],
        ["PlaylistEmpty"] = ["播放列表为空：在共享内容或播放时点「＋」加入", "Playlist is empty: click ＋ on shared or playing items to add", "Wiedergabeliste leer: ＋ bei freigegebenen Elementen klicken", "Liste vide : cliquez sur ＋ pour ajouter", "Lista vacía: haga clic en ＋ para añadir", "القائمة فارغة: انقر ＋ للإضافة", "プレイリストが空です：共有・再生中に「＋」で追加", "재생 목록이 비어 있습니다: ＋로 추가", "播放清單為空：在共享內容或播放時點「＋」加入"],

        // —— 控制条 / 播放模式 ——
        ["AudioOutput"] = ["音频输出", "Audio output", "Audioausgabe", "Sortie audio", "Salida de audio", "إخراج الصوت", "音声出力", "오디오 출력", "音訊輸出"],
        ["Rate"] = ["倍速", "Speed", "Geschwindigkeit", "Vitesse", "Velocidad", "السرعة", "再生速度", "배속", "倍速"],
        ["ModeListLoop"] = ["列表循环", "List loop", "Liste wiederholen", "Boucle de la liste", "Repetir lista", "تكرار القائمة", "リストループ", "목록 반복", "清單循環"],
        ["ModeSequential"] = ["顺序播放", "Sequential", "Nacheinander", "Séquentiel", "Secuencial", "تسلسلي", "順次再生", "순차 재생", "順序播放"],
        ["ModeSingleLoop"] = ["单曲循环", "Single loop", "Einzelstück wiederholen", "Répéter le titre", "Repetir uno", "تكرار مقطع واحد", "単曲ループ", "한 곡 반복", "單曲循環"],
        ["ModeShuffle"] = ["随机播放", "Shuffle", "Zufallswiedergabe", "Lecture aléatoire", "Aleatorio", "عشوائي", "シャッフル", "셔플", "隨機播放"],
        ["PlayModeTip"] = ["播放模式：{0}（点击切换）", "Play mode: {0} (click to switch)", "Wiedergabemodus: {0} (klicken zum Wechseln)", "Mode de lecture : {0} (cliquez pour changer)", "Modo: {0} (haga clic para cambiar)", "وضع التشغيل: {0} (انقر للتبديل)", "再生モード：{0}（クリックで切替）", "재생 모드: {0} (클릭하여 전환)", "播放模式：{0}（點擊切換）"],
        ["LocalSoundTip"] = ["投屏时本地静音，点此恢复声音", "Local audio muted while casting; click to restore", "Lokaler Ton während der Übertragung stumm; hier wiederherstellen", "Audio local coupé pendant le cast ; cliquez pour rétablir", "Audio local silenciado al transmitir; haga clic para restaurar", "الصوت المحلي مكتوم أثناء البث؛ انقر للاستعادة", "キャスト中はローカル音声をミュート、クリックで復元", "캐스팅 중 로컬 음소거, 클릭하여 복원", "投屏時本機靜音，點此恢復聲音"],

        // —— 状态栏 ——
        ["SubtitleOff"] = ["AI 字幕：未启用", "AI Subtitles: Off", "KI-Untertitel: Aus", "Sous-titres IA : Désactivés", "Subtítulos IA: Desactivados", "الترجمة الذكية: معطلة", "AI 字幕：オフ", "AI 자막: 꺼짐", "AI 字幕：未啟用"],
        ["PlayCore"] = ["播放内核：libVLC 运行时", "Playback core: libVLC runtime", "Wiedergabekern: libVLC-Laufzeit", "Noyau de lecture : runtime libVLC", "Núcleo: entorno libVLC", "نواة التشغيل: وقت تشغيل libVLC", "再生コア：libVLC ランタイム", "재생 코어: libVLC 런타임", "播放核心：libVLC 執行環境"],

        // —— VM 动态状态 ——
        ["StatusPreparing"] = ["正在准备播放组件", "Preparing playback components", "Wiedergabekomponenten werden vorbereitet", "Préparation des composants de lecture", "Preparando componentes", "جارٍ تحميل مكونات التشغيل", "再生コンポーネントを準備中", "재생 구성 요소 준비 중", "正在準備播放元件"],
        ["StatusStopped"] = ["播放已停止，缓存已释放", "Playback stopped, cache released", "Wiedergabe gestoppt, Cache freigegeben", "Lecture arrêtée, cache libéré", "Reproducción detenida, caché liberada", "تم إيقاف التشغيل وتحرير الذاكرة", "再生を停止し、キャッシュを解放しました", "재생이 정지되고 캐시가 해제되었습니다", "播放已停止，快取已釋放"],
        ["StatusReady"] = ["已就绪，选择设备浏览或打开文件播放", "Ready. Select a device or open a file to play.", "Bereit. Gerät auswählen oder Datei öffnen.", "Prêt. Choisissez un appareil ou ouvrez un fichier.", "Listo. Elija un dispositivo o abra un archivo.", "جاهز. اختر جهازاً أو افتح ملفاً.", "準備完了。デバイス選択またはファイルを開いてください。", "준비되었습니다. 장치를 선택하거나 파일을 여세요.", "已就緒，選擇裝置瀏覽或開啟檔案播放"],
        ["StatusPlaying"] = ["正在播放：{0}", "Now playing: {0}", "Es läuft: {0}", "Lecture en cours : {0}", "Reproduciendo: {0}", "جارٍ التشغيل: {0}", "再生中：{0}", "재생 중: {0}", "正在播放：{0}"],
        ["StatusPlayingNetwork"] = ["正在播放网络媒体：{0}", "Playing network media: {0}", "Netzwerkmedium läuft: {0}", "Lecture du média réseau : {0}", "Reproduciendo medio en red: {0}", "تشغيل وسيط الشبكة: {0}", "ネットワークメディアを再生中：{0}", "네트워크 미디어 재생 중: {0}", "正在播放網路媒體：{0}"],
        ["StatusNoPlayableUrl"] = ["该媒体没有可直接播放的网络地址", "This media has no directly playable network address", "Dieses Medium hat keine direkt abspielbare Netzwerkadresse", "Ce média n'a pas d'adresse réseau directement lisible", "Este medio no tiene dirección de red reproducible", "هذا الوسيط ليس له عنوان شبكة قابل للتشغيل", "このメディアには直接再生できるネットワークアドレスがありません", "이 미디어에는 직접 재생 가능한 네트워크 주소가 없습니다", "該媒體沒有可直接播放的網路位址"],
        ["StatusAddedPlaylist"] = ["已加入播放列表：{0}", "Added to playlist: {0}", "Zur Wiedergabeliste hinzugefügt: {0}", "Ajouté à la liste : {0}", "Añadido a la lista: {0}", "أضيف إلى القائمة: {0}", "プレイリストに追加：{0}", "재생 목록에 추가: {0}", "已加入播放清單：{0}"],
        ["StatusRemovedPlaylist"] = ["已从播放列表移除：{0}", "Removed from playlist: {0}", "Aus der Liste entfernt: {0}", "Retiré de la liste : {0}", "Eliminado de la lista: {0}", "أُزيل من القائمة: {0}", "プレイリストから削除：{0}", "재생 목록에서 제거: {0}", "已從播放清單移除：{0}"],
        ["StatusPlaylistCleared"] = ["播放列表已清空", "Playlist cleared", "Wiedergabeliste geleert", "Liste vidée", "Lista vaciada", "تم مسح القائمة", "プレイリストをクリアしました", "재생 목록이 비워졌습니다", "播放清單已清空"],
        ["StatusDirItems"] = ["{0} · 共 {1} 项", "{0} · {1} items", "{0} · {1} Einträge", "{0} · {1} éléments", "{0} · {1} elementos", "{0} · {1} عناصر", "{0} · {1} 件", "{0} · {1}개", "{0} · 共 {1} 項"],
        ["StatusReadFail"] = ["读取共享内容失败：{0}", "Failed to read shared content: {0}", "Freigaben konnten nicht gelesen werden: {0}", "Échec de lecture du contenu partagé : {0}", "Error al leer contenido compartido: {0}", "فشل قراءة المحتوى المشترك: {0}", "共有内容の読み取りに失敗：{0}", "공유 내용을 읽지 못했습니다: {0}", "讀取共享內容失敗：{0}"],
        ["StatusSubtitleOn"] = ["AI 字幕已开启", "AI subtitles on", "KI-Untertitel aktiviert", "Sous-titres IA activés", "Subtítulos IA activados", "الترجمة الذكية مفعلة", "AI 字幕をオンにしました", "AI 자막이 켜졌습니다", "AI 字幕已開啟"],
        ["StatusSubtitleOff"] = ["AI 字幕已关闭", "AI subtitles off", "KI-Untertitel deaktiviert", "Sous-titres IA désactivés", "Subtítulos IA desactivados", "الترجمة الذكية معطلة", "AI 字幕をオフにしました", "AI 자막이 꺼졌습니다", "AI 字幕已關閉"],
        ["StatusSequentialEnd"] = ["顺序播放：已到列表末尾", "Sequential: end of list", "Nacheinander: Ende der Liste", "Séquentiel : fin de la liste", "Secuencial: fin de la lista", "تسلسلي: نهاية القائمة", "順次再生：リスト末尾です", "순차 재생: 목록 끝", "順序播放：已到清單末尾"],
        ["StatusMode"] = ["播放模式：{0}", "Play mode: {0}", "Wiedergabemodus: {0}", "Mode de lecture : {0}", "Modo de reproducción: {0}", "وضع التشغيل: {0}", "再生モード：{0}", "재생 모드: {0}", "播放模式：{0}"],

        // —— 设置页标签与字段 ——
        ["TabPlayDecode"] = ["播放与解码", "Playback & Decode", "Wiedergabe & Dekodierung", "Lecture et décodage", "Reproducción y decodificación", "التشغيل وفك الترميز", "再生とデコード", "재생 및 디코딩", "播放與解碼"],
        ["TabNetwork"] = ["网络", "Network", "Netzwerk", "Réseau", "Red", "الشبكة", "ネットワーク", "네트워크", "網路"],
        ["TabSubtitle"] = ["AI 字幕", "AI Subtitles", "KI-Untertitel", "Sous-titres IA", "Subtítulos IA", "الترجمة الذكية", "AI 字幕", "AI 자막", "AI 字幕"],
        ["TabCache"] = ["缓存", "Cache", "Cache", "Cache", "Caché", "الذاكرة المؤقتة", "キャッシュ", "캐시", "快取"],
        ["TabComponents"] = ["组件", "Components", "Komponenten", "Composants", "Componentes", "المكونات", "コンポーネント", "구성 요소", "元件"],
        ["TabAbout"] = ["关于", "About", "Über", "À propos", "Acerca de", "حول", "バージョン情報", "정보", "關於"],
        ["TabAppearance"] = ["外观", "Appearance", "Darstellung", "Apparence", "Apariencia", "المظهر", "外観", "외관", "外觀"],
        ["UiLanguage"] = ["界面语言", "Interface language", "Oberflächensprache", "Langue de l'interface", "Idioma de la interfaz", "لغة الواجهة", "表示言語", "인터페이스 언어", "介面語言"],
        ["FollowSystem"] = ["跟随系统（默认）", "Follow system (default)", "System folgen (Standard)", "Suivre le système (par défaut)", "Seguir el sistema (predeterminado)", "اتباع النظام (افتراضي)", "システムに従う（既定）", "시스템 설정 따르기 (기본)", "跟隨系統（預設）"],
        ["ThemeColor"] = ["主题色", "Theme color", "Akzentfarbe", "Couleur du thème", "Color del tema", "لون المظهر", "テーマカラー", "테마 색상", "主題色"],
        ["DecodeMode"] = ["解码模式", "Decode mode", "Dekodiermodus", "Mode de décodage", "Modo de decodificación", "وضع فك الترميز", "デコードモード", "디코딩 모드", "解碼模式"],
        ["AutoRecommended"] = ["自动（推荐）", "Auto (recommended)", "Automatisch (empfohlen)", "Automatique (recommandé)", "Automático (recomendado)", "تلقائي (موصى به)", "自動（推奨）", "자동 (권장)", "自動（建議）"],
        ["LicenseGpl"] = ["许可证：GPLv3", "License: GPLv3", "Lizenz: GPLv3", "Licence : GPLv3", "Licencia: GPLv3", "الترخيص: GPLv3", "ライセンス: GPLv3", "라이선스: GPLv3", "授權：GPLv3"],
        ["ThirdParty"] = ["第三方组件：libVLC 运行时（内含 FFmpeg 解码）、Vosk 语音识别、NAudio 音频捕获", "Third-party: libVLC runtime (with FFmpeg), Vosk speech recognition, NAudio capture", "Drittanbieter: libVLC-Laufzeit (mit FFmpeg), Vosk-Spracherkennung, NAudio", "Tierce : runtime libVLC (avec FFmpeg), Vosk, NAudio", "Terceros: libVLC (con FFmpeg), Vosk, NAudio", "أطراف ثالثة: libVLC (مع FFmpeg)، Vosk، NAudio", "サードパーティ: libVLC（FFmpeg 内蔵）、Vosk、NAudio", "서드파티: libVLC(FFmpeg 포함), Vosk, NAudio", "第三方元件：libVLC 執行環境（內含 FFmpeg）、Vosk 語音辨識、NAudio 音訊擷取"],
        ["AboutDesc"] = ["Windows 桌面端局域网共享浏览与本地播放双模播放器", "Windows desktop player for LAN sharing browsing and local playback", "Windows-Player für LAN-Freigaben und lokale Wiedergabe", "Lecteur Windows pour partages LAN et lecture locale", "Reproductor Windows para compartir en LAN y reproducción local", "مشغل Windows للتصفح المشترك على الشبكة والتشغيل المحلي", "Windows デスクトップ向け LAN 共有ブラウズとローカル再生プレーヤー", "Windows 데스크톱 LAN 공유 탐색 및 로컬 재생 플레이어", "Windows 桌面端區域網路共享瀏覽與本機播放雙模播放器"],

        // —— 补充：投屏 / 字幕 / 标题上下文 ——
        ["Cast"] = ["投屏", "Cast", "Übertragen", "Diffuser", "Transmitir", "البث", "キャスト", "캐스트", "投屏"],
        ["StopCast"] = ["停止投屏", "Stop casting", "Übertragung stoppen", "Arrêter la diffusion", "Detener transmisión", "إيقاف البث", "キャストを停止", "캐스팅 중지", "停止投屏"],
        ["LocalSound"] = ["本地声音", "Local sound", "Lokaler Ton", "Son local", "Sonido local", "الصوت المحلي", "ローカル音声", "로컬 소리", "本機聲音"],
        ["LocalMute"] = ["本地静音", "Mute local", "Lokal stummschalten", "Couper le son local", "Silenciar local", "كتم الصوت المحلي", "ローカルをミュート", "로컬 음소거", "本機靜音"],
        ["CastTipCasting"] = ["点击直接停止投屏并清空接收端画面", "Click to stop casting and clear the receiver", "Klick stoppt die Übertragung und löscht den Empfänger", "Cliquez pour arrêter et vider le récepteur", "Haga clic para detener y vaciar el receptor", "انقر للإيقاف ومسح شاشة المستقبل", "クリックでキャスト停止と受信側をクリア", "클릭하여 캐스팅 중지 및 수신기 지우기", "點擊直接停止投屏並清空接收端畫面"],
        ["CastTipReady"] = ["点击选择设备投屏（从本机当前进度开始）", "Click to select a device (starts from current position)", "Klicken, um Gerät zu wählen (ab aktueller Position)", "Cliquez pour choisir un appareil (depuis la position actuelle)", "Haga clic para elegir dispositivo (desde la posición actual)", "انقر لاختيار جهاز (من الموضع الحالي)", "クリックでデバイス選択（現在位置から開始）", "클릭하여 장치 선택 (현재 위치부터)", "點擊選擇裝置投屏（從本機當前進度開始）"],
        ["CastTipNoPlay"] = ["请先播放本地文件或设备共享内容，再投屏", "Play a local file or shared item before casting", "Erst lokale Datei oder Freigabe abspielen, dann übertragen", "Lisez un fichier local ou un partage avant de diffuser", "Reproduzca un archivo antes de transmitir", "شغّل ملفاً محلياً قبل البث", "再生してからキャストしてください", "재생한 후 캐스팅하세요", "請先播放本機檔案或裝置共享內容，再投屏"],
        ["FirstUse"] = ["· 首次使用", "· First run", "· Erste-use", "· Première utilisation", "· Primera vez", "· أول تشغيل", "· 初回使用", "· 첫 사용", "· 首次使用"],
        ["WelcomeUse"] = ["· 欢迎使用", "· Welcome", "· Willkommen", "· Bienvenue", "· Bienvenido", "· مرحباً", "· ようこそ", "· 환영합니다", "· 歡迎使用"],
        ["PlayingScene"] = ["· 播放中", "· Playing", "· Wiedergabe", "· Lecture", "· Reproduciendo", "· قيد التشغيل", "· 再生中", "· 재생 중", "· 播放中"],
        ["FullscreenScene"] = ["· 全屏", "· Fullscreen", "· Vollbild", "· Plein écran", "· Pantalla completa", "· ملء الشاشة", "· 全画面", "· 전체 화면", "· 全螢幕"],
        ["ShareScene"] = ["· 共享", "· Shares", "· Freigaben", "· Partages", "· Recursos", "· المشاركة", "· 共有", "· 공유", "· 共享"],
        ["SubtitleOffShort"] = ["未启用", "Off", "Aus", "Désactivés", "Desactivados", "معطل", "オフ", "꺼짐", "未啟用"],
        ["WaitingDownloadShort"] = ["等待下载", "Waiting to download", "Warten auf Download", "En attente", "Esperando", "في الانتظار", "待機中", "대기 중", "等待下載"],
        ["StatusPreparingShort"] = ["正在准备播放组件", "Preparing playback components", "Komponenten werden vorbereitet", "Préparation des composants", "Preparando componentes", "جارٍ التحميل", "準備中", "준비 중", "正在準備播放元件"],
        ["TipRefreshDevices"] = ["刷新局域网设备列表", "Refresh LAN device list", "LAN-Geräteliste aktualisieren", "Actualizar la lista de dispositivos LAN", "Actualizar lista de dispositivos LAN", "تحديث قائمة أجهزة الشبكة", "LAN デバイス一覧を更新", "LAN 장치 목록 새로 고침", "重新整理區域網路裝置清單"],
        ["TipAddToPlaylist"] = ["把当前播放的媒体加入播放列表", "Add current media to playlist", "Aktuelles Medium zur Liste hinzufügen", "Ajouter le média actuel à la liste", "Añadir el medio actual a la lista", "إضافة الوسيط الحالي إلى القائمة", "再生中のメディアをプレイリストに追加", "재생 중인 미디어를 목록에 추가", "把目前播放的媒體加入播放清單"],
        ["TipTogglePlaylist"] = ["显示/隐藏播放列表", "Show/hide playlist", "Wiedergabeliste ein-/ausblenden", "Afficher/masquer la liste", "Mostrar/ocultar la lista", "إظهار/إخفاء القائمة", "プレイリストの表示/非表示", "재생 목록 표시/숨기기", "顯示/隱藏播放清單"],
        ["TipHelp"] = ["使用说明书与关于", "User manual and about", "Handbuch und Über", "Guide et à propos", "Manual y acerca de", "دليل المستخدم وحول", "説明書とバージョン情報", "사용 설명서 및 정보", "使用說明書與關於"],
        ["TipParentDir"] = ["返回上一级目录", "Back to parent folder", "Zum übergeordneten Ordner", "Dossier parent", "Carpeta superior", "المجلد الأعلى", "親フォルダーに戻る", "상위 폴더로", "返回上一層目錄"],
        ["TipReturnPlay"] = ["回到当前正在播放的画面", "Back to current playback", "Zur laufenden Wiedergabe", "Retour à la lecture en cours", "Volver a la reproducción", "العودة للتشغيل الحالي", "再生中の画面に戻る", "현재 재생 화면으로", "回到目前正在播放的畫面"],
        ["TipSelectAudio"] = ["选择音频输出设备", "Select audio output device", "Audioausgabegerät wählen", "Choisir la sortie audio", "Seleccionar salida de audio", "اختيار جهاز إخراج الصوت", "音声出力デバイスを選択", "오디오 출력 장치 선택", "選擇音訊輸出裝置"],
    };

    private int currentIndex;

    public LocalizationService()
    {
        currentIndex = 0; // 构造时默认简中；App 启动后调用 ResolveSystemLanguage()
    }

    public string Language => LanguageCodes[currentIndex];

    public bool IsRightToLeft => Language == "ar";

    public IReadOnlyList<string> SupportedLanguages => LanguageCodes;

    public string GetDisplayName(string code)
    {
        var idx = Array.IndexOf(LanguageCodes, code);
        return idx >= 0 ? DisplayNames[idx] : code;
    }

    public string Get(string key, params object[] args)
    {
        if (!Texts.TryGetValue(key, out var values))
            return key;
        var text = values[Math.Clamp(currentIndex, 0, values.Length - 1)];
        return args.Length == 0 ? text : string.Format(text, args);
    }

    public event Action? LanguageChanged;

    /// <summary>解析系统语言：命中支持项则用之，否则回退简中。返回语言代码。</summary>
    public string ResolveSystemLanguage()
    {
        var name = CultureInfo.CurrentUICulture.Name;
        if (string.Equals(name, "zh-Hans", StringComparison.OrdinalIgnoreCase))
            return "zh-CN";
        if (string.Equals(name, "zh-Hant", StringComparison.OrdinalIgnoreCase))
            return "zh-TW";

        var prefix = name.Split('-')[0].ToLowerInvariant();
        foreach (var code in LanguageCodes)
            if (code.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return code;
        return "zh-CN";
    }

    public void SetLanguage(string code)
    {
        var idx = code == "auto" ? Array.IndexOf(LanguageCodes, ResolveSystemLanguage()) : Array.IndexOf(LanguageCodes, code);
        if (idx < 0) idx = 0;
        currentIndex = idx;
        ApplyToResources();
        LanguageChanged?.Invoke();
    }

    /// <summary>把当前语言所有文案注入 Application.Resources，供 XAML DynamicResource 绑定。</summary>
    public void ApplyToResources()
    {
        var resources = Application.Current?.Resources;
        if (resources is null) return;
        foreach (var kv in Texts)
        {
            var text = kv.Value[Math.Clamp(currentIndex, 0, kv.Value.Length - 1)];
            resources[kv.Key] = text;
        }
    }
}
