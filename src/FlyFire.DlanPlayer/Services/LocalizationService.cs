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

        // —— 补全：设置页字段与说明 ——
        ["SettingsTitle"] = ["设置", "Settings", "Einstellungen", "Paramètres", "Ajustes", "الإعدادات", "設定", "설정", "設定"],
        ["LangFollowHint"] = ["默认跟随系统；切换后立即生效。", "Follows the system by default; changes apply immediately.", "Standardmäßig systemgesteuert; Änderungen gelten sofort.", "Par défaut le système ; changements effectifs immédiatement.", "Por defecto sigue al sistema; los cambios se aplican al instante.", "افتراضياً يتبع النظام؛ التغييرات تسري فوراً.", "既定ではシステムに従います。変更は即時反映されます。", "기본적으로 시스템을 따르며 변경 즉시 적용됩니다.", "預設跟隨系統；切換後立即生效。"],
        ["ThemeApplyHint"] = ["选择后即时应用到全界面。", "Applied to the whole UI immediately.", "Wird sofort auf die gesamte Oberfläche angewendet.", "Appliqué immédiatement à toute l'interface.", "Se aplica a toda la interfaz al instante.", "يُطبق على الواجهة بالكامل فوراً.", "選択後すぐに画面全体へ反映されます。", "선택 즉시 전체 화면에 적용됩니다.", "選擇後即時套用到全介面。"],
        ["DecodeAuto"] = ["自动（推荐）", "Auto (recommended)", "Automatisch (empfohlen)", "Automatique (recommandé)", "Automático (recomendado)", "تلقائي (موصى به)", "自動（推奨）", "자동 (권장)", "自動（建議）"],
        ["DecodeD3D11"] = ["硬件解码 D3D11VA", "Hardware D3D11VA", "Hardware-Dekodierung D3D11VA", "Décodage matériel D3D11VA", "Decodificación por hardware D3D11VA", "فك ترميز عتادي D3D11VA", "ハードウェアデコード D3D11VA", "하드웨어 디코딩 D3D11VA", "硬體解碼 D3D11VA"],
        ["DecodeDXVA2"] = ["硬件解码 DXVA2", "Hardware DXVA2", "Hardware-Dekodierung DXVA2", "Décodage matériel DXVA2", "Decodificación por hardware DXVA2", "فك ترميز عتادي DXVA2", "ハードウェアデコード DXVA2", "하드웨어 디코딩 DXVA2", "硬體解碼 DXVA2"],
        ["DecodeSoftware"] = ["软件解码", "Software decoding", "Software-Dekodierung", "Décodage logiciel", "Decodificación por software", "فك ترميز برمجي", "ソフトウェアデコード", "소프트웨어 디코딩", "軟體解碼"],
        ["DecodeHint"] = ["自动由 libVLC 选择；软解兼容性最好，硬解占用更低。", "Auto lets libVLC decide; software is most compatible, hardware uses fewer resources.", "Automatisch wählt libVLC; Software ist kompatibler, Hardware sparsamer.", "Auto laisse libVLC choisir ; le logiciel est plus compatible, le matériel consomme moins.", "Auto deja que libVLC elija; software es más compatible, hardware consume menos.", "تلقائي يترك libVLC يختار؛ البرمجي أكثر توافقاً والعتادي أقل استهلاكاً.", "自動は libVLC が選択。ソフトは互換性が高く、ハードは負荷が低いです。", "자동은 libVLC가 선택합니다. 소프트는 호환성이 높고 하드는 부하가 적습니다.", "自動由 libVLC 選擇；軟解相容性最佳，硬解占用較低。"],
        ["GpuAdapter"] = ["显卡 / 解码器", "GPU / decoder", "GPU / Dekoder", "GPU / décodeur", "GPU / decodificador", "بطاقة الرسوميات / وحدة فك الترميز", "GPU / デコーダー", "GPU / 디코더", "顯示卡 / 解碼器"],
        ["GpuAuto"] = ["自动（由系统选择）", "Auto (system chooses)", "Automatisch (Systemauswahl)", "Automatique (choix du système)", "Automático (elige el sistema)", "تلقائي (يختاره النظام)", "自動（システムが選択）", "자동 (시스템이 선택)", "自動（由系統選擇）"],
        ["GpuHint"] = ["多显卡时可选具体适配器；通过 libVLC 的 direct3d11-adapter 生效，仅硬件解码路径有意义。", "With multiple GPUs you can pick an adapter; applies via libVLC direct3d11-adapter, only for hardware decoding.", "Bei mehreren GPUs Adapter wählbar; wirkt über libVLC direct3d11-adapter, nur bei Hardware-Dekodierung.", "Avec plusieurs GPU, choisissez un adaptateur ; via libVLC direct3d11-adapter, uniquement en décodage matériel.", "Con varias GPU elija un adaptador; se aplica con libVLC direct3d11-adapter, solo en decodificación por hardware.", "مع بطاقات متعددة اختر المحول؛ عبر libVLC direct3d11-adapter، للترييز العتادي فقط.", "複数 GPU の場合はアダプタを選択可能。libVLC の direct3d11-adapter 経由、ハード解碼時のみ有効。", "GPU가 여러 개면 어댑터 선택 가능. libVLC direct3d11-adapter 적용, 하드웨어 디코딩에서만 유효.", "多顯示卡時可選具體適配器；透過 libVLC 的 direct3d11-adapter 生效，僅硬體解碼路徑有意義。"],
        ["ApplyDecode"] = ["应用解码设置", "Apply decode settings", "Dekodiereinstellungen anwenden", "Appliquer les réglages de décodage", "Aplicar ajustes de decodificación", "تطبيق إعدادات فك الترميز", "デコード設定を適用", "디코딩 설정 적용", "套用解碼設定"],
        ["ApplyDecodeHint"] = ["应用后会重建播放内核并立即生效；若正在播放会自动续播。", "Rebuilds the playback core and applies immediately; current playback resumes automatically.", "Wiedergabekern wird neu erstellt und sofort angewendet; laufende Wiedergabe läuft weiter.", "Reconstruit le noyau de lecture et applique immédiatement ; la lecture en cours reprend.", "Reconstruye el núcleo y aplica al instante; la reproducción actual continúa.", "يعيد بناء نواة التشغيل ويطبق فوراً؛ التشغيل الجاري يستمر تلقائياً.", "再生コアを再構築して即時反映。再生中なら自動で再開します。", "재생 코어를 다시 만들어 즉시 적용합니다. 재생 중이면 자동으로 이어서 재생합니다.", "套用後會重建播放核心並立即生效；若正在播放會自動續播。"],
        ["DiscoveryWindow"] = ["设备发现窗口（秒）", "Device discovery window (s)", "Geräteerkennungsfenster (s)", "Fenêtre de découverte (s)", "Ventana de descubrimiento (s)", "نافذة اكتشاف الأجهزة (ث)", "デバイス検出時間（秒）", "장치 검색 창 (초)", "裝置發現視窗（秒）"],
        ["DiscoveryWindowHint"] = ["SSDP 搜索持续时长，越大越容易发现慢响应设备，但刷新更慢（2–30）。", "SSDP search duration; longer finds slow devices but refreshes slower (2–30).", "SSDP-Suchdauer; länger findet langsame Geräte, dauert aber länger (2–30).", "Durée de recherche SSDP ; plus long détecte les appareils lents mais ralentit l'actualisation (2–30).", "Duración de búsqueda SSDP; más largo detecta dispositivos lentos pero actualiza más despacio (2–30).", "مدة بحث SSDP؛ الأطول يكتشف الأجهزة البطيئة لكن التحديث أبطأ (2–30).", "SSDP 検索時間。長いほど応答の遅いデバイスを見つけやすくなりますが更新が遅くなります（2〜30）。", "SSDP 검색 시간. 길수록 느린 장치를 찾기 쉽지만 새로고침이 느려집니다 (2–30).", "SSDP 搜尋持續時間，越大越容易發現慢回應裝置，但更新更慢（2–30）。"],
        ["CastDiscovery"] = ["投屏设备快速发现（秒）", "Cast device quick discovery (s)", "Schnelle Erkennung von Cast-Geräten (s)", "Découverte rapide des appareils de diffusion (s)", "Descubrimiento rápido de dispositivos de transmisión (s)", "اكتشاف سريع لأجهزة البث (ث)", "キャスト機器の簡易検出（秒）", "캐스트 장치 빠른 검색 (초)", "投屏裝置快速發現（秒）"],
        ["CastDiscoveryHint"] = ["点击投屏按钮时的短窗口发现时长（1–15）。", "Short discovery window when clicking Cast (1–15).", "Kurzes Erkennungsfenster beim Klick auf Übertragen (1–15).", "Fenêtre courte lors du clic sur Diffuser (1–15).", "Ventana corta al hacer clic en Transmitir (1–15).", "نافذة قصيرة عند النقر على البث (1–15).", "キャストボタン押下時の短い検出時間（1〜15）。", "캐스트 버튼을 누를 때 짧은 검색 시간 (1–15).", "點擊投屏按鈕時的短視窗發現時間（1–15）。"],
        ["SoapTimeout"] = ["DLNA 请求超时（秒）", "DLNA request timeout (s)", "DLNA-Zeitüberschreitung (s)", "Délai d'attente DLNA (s)", "Tiempo de espera DLNA (s)", "مهلة طلب DLNA (ث)", "DLNA リクエスト タイムアウト（秒）", "DLNA 요청 시간 초과 (초)", "DLNA 要求逾時（秒）"],
        ["SoapTimeoutHint"] = ["共享浏览与投屏控制的 SOAP 请求超时（3–60）。", "SOAP timeout for share browsing and cast control (3–60).", "SOAP-Zeitüberschreitung für Freigaben und Übertragung (3–60).", "Délai SOAP pour la navigation et le contrôle de diffusion (3–60).", "Tiempo SOAP para explorar recursos y controlar la transmisión (3–60).", "مهلة SOAP لتصفح المشاركة والتحكم بالبث (3–60).", "共有ブラウズとキャスト制御の SOAP タイムアウト（3〜60）。", "공유 탐색 및 캐스트 제어의 SOAP 시간 초과 (3–60).", "共享瀏覽與投屏控制的 SOAP 要求逾時（3–60）。"],
        ["BrowsePageSize"] = ["共享列表每页条数", "Items per share page", "Einträge pro Freigabeseite", "Éléments par page de partage", "Elementos por página de recursos", "عناصر كل صفحة مشاركة", "共有リストの 1 ページ件数", "공유 목록 페이지당 항목 수", "共享清單每頁筆數"],
        ["BrowsePageSizeHint"] = ["向设备请求共享内容的单次条数，内容特别多可调大（100–5000）。", "Items requested per call; raise for very large libraries (100–5000).", "Einträge pro Abruf; bei vielen Inhalten erhöhen (100–5000).", "Éléments par requête ; à augmenter pour les grandes bibliothèques (100–5000).", "Elementos por solicitud; aumentar para bibliotecas grandes (100–5000).", "عناصر لكل طلب؛ زدها للمكتبات الكبيرة (100–5000).", "一度に要求する件数。内容が多い場合は大きくできます（100〜5000）。", "한 번에 요청하는 항목 수. 콘텐츠가 많으면 늘릴 수 있습니다 (100–5000).", "向裝置要求共享內容的單次筆數，內容很多時可调大（100–5000）。"],
        ["ApplyNetwork"] = ["应用网络设置", "Apply network settings", "Netzwerkeinstellungen anwenden", "Appliquer les réglages réseau", "Aplicar ajustes de red", "تطبيق إعدادات الشبكة", "ネットワーク設定を適用", "네트워크 설정 적용", "套用網路設定"],
        ["ApplyNetworkHint"] = ["局域网请求始终直连、不走系统代理，以避免 192.168 网段被代理拦截。", "LAN requests always connect directly, bypassing system proxies to avoid interception.", "LAN-Anfragen siempre direkt, ohne Systemproxy, um 192.168-Netze nicht zu blockieren.", "Les requêtes LAN passent toujours en direct, sans proxy système, pour éviter le blocage du réseau 192.168.", "Las solicitudes LAN siempre van directas, sin proxy del sistema, para evitar bloqueos en 192.168.", "طلبات الشبكة المحلية مباشرة دائماً دون وكيل النظام لتجنب حجب 192.168.", "LAN 要求は常に直接接続し、システム プロキシを通さないため 192.168 网段の遮断を避けます。", "LAN 요청은 항상 직접 연결하며 시스템 프록시를 우회해 192.168 대역 차단을 피합니다.", "區域網路要求一律直連、不經系統代理，避免 192.168 網段被代理攔截。"],
        ["SubtitleIntro"] = ["本地 AI 字幕：Vosk 中文轻量模型，随播放逐句实时识别。", "Local AI subtitles: lightweight Vosk Chinese model, real-time sentence recognition.", "Lokale KI-Untertitel: leichtes Vosk-Chinesisch-Modell, Echtzeit-Erkennung Satz für Satz.", "Sous-titres IA locaux : modèle chinois Vosk léger, reconnaissance en temps réel phrase par phrase.", "Subtítulos IA locales: modelo chino ligero Vosk, reconocimiento en tiempo real frase por frase.", "ترجمة ذكية محلية: نموذج Vosk الصيني الخفيف، التعرف في الوقت الفعلي جملة بجملة.", "ローカル AI 字幕：軽量 Vosk 中国語モデル、再生に合わせて逐次リアルタイム認識。", "로컬 AI 자막: 경량 Vosk 중국어 모델, 재생 중 실시간 문장 인식.", "本機 AI 字幕：Vosk 中文輕量模型，随播放逐句即時辨識。"],
        ["SubtitleFontSize"] = ["字幕字号", "Subtitle font size", "Untertitel-Schriftgröße", "Taille de police des sous-titres", "Tamaño de fuente de subtítulos", "حجم خط الترجمة", "字幕のフォントサイズ", "자막 글꼴 크기", "字幕字級"],
        ["SubtitleFontSizeHint"] = ["画面字幕字体大小（12–48）。", "On-screen subtitle font size (12–48).", "Schriftgröße der Untertitel (12–48).", "Taille des sous-titres à l'écran (12–48).", "Tamaño de los subtítulos en pantalla (12–48).", "حجم خط الترجمة على الشاشة (12–48).", "画面字幕のフォントサイズ（12〜48）。", "화면 자막 글꼴 크기 (12–48).", "畫面字幕字型大小（12–48）。"],
        ["SubtitleTop"] = ["字幕显示在画面顶部（默认底部）", "Show subtitles at top (default bottom)", "Untertitel oben anzeigen (standard unten)", "Afficher en haut (par défaut en bas)", "Mostrar arriba (por defecto abajo)", "إظهار الترجمة أعلى الشاشة (الافتراضي أسفل)", "字幕を画面上部に表示（既定は下部）", "자막을 화면 위에 표시 (기본은 아래)", "字幕顯示在畫面頂部（預設底部）"],
        ["SubtitlePartial"] = ["显示临时识别结果（识别中实时刷新，关闭则仅显示确认后的句子）", "Show interim results (live while recognizing; off shows confirmed sentences only)", "Zwischenergebnisse anzeigen (live; aus = nur bestätigte Sätze)", "Afficher les résultats intermédiaires (en direct ; sinon phrases confirmées)", "Mostrar resultados parciales (en vivo; si no, solo frases confirmadas)", "إظهار النتائج المؤقتة (مباشر؛ إيقاف = الجمل المؤكدة فقط)", "途中結果を表示（認識中はリアルタイム、オフなら確定文のみ）", "중간 결과 표시 (인식 중 실시간, 끄면 확정 문장만)", "顯示暫時辨識結果（辨識中即時更新，關閉則只顯示確認後的句子）"],
        ["ApplySubtitle"] = ["应用字幕显示设置", "Apply subtitle display settings", "Untertitelanzeige anwenden", "Appliquer l'affichage des sous-titres", "Aplicar ajustes de subtítulos", "تطبيق إعدادات عرض الترجمة", "字幕表示設定を適用", "자막 표시 설정 적용", "套用字幕顯示設定"],
        ["SubtitleModel"] = ["字幕模型", "Subtitle model", "Untertitelmodell", "Modèle de sous-titres", "Modelo de subtítulos", "نموذج الترجمة", "字幕モデル", "자막 모델", "字幕模型"],
        ["DownloadModel"] = ["下载 / 重新下载模型", "Download / re-download model", "Modell herunterladen / erneut", "Télécharger / retélécharger le modèle", "Descargar / volver a descargar", "تنزيل / إعادة تنزيل النموذج", "モデルをダウンロード / 再ダウンロード", "모델 다운로드 / 다시 다운로드", "下載 / 重新下載模型"],
        ["DeleteModel"] = ["删除模型", "Delete model", "Modell löschen", "Supprimer le modèle", "Eliminar modelo", "حذف النموذج", "モデルを削除", "모델 삭제", "刪除模型"],
        ["SubtitleModelHint"] = ["模型约 42 MB，首次下载后本地缓存；删除后可重新下载。识别需允许系统音频被捕获。", "Model is ~42 MB, cached after first download; can be re-downloaded. Recognition needs system audio capture.", "Modell ca. 42 MB, nach erstem Download lokal gespeichert; erneut ladbar. Erkennung benötigt Systemaudio-Zugriff.", "Modèle ~42 Mo, mis en cache après le premier téléchargement. La reconnaissance nécessite la capture audio.", "El modelo ~42 MB se guarda tras la primera descarga. El reconocimiento requiere capturar el audio del sistema.", "النموذج ~42 ميغابايت، يُخزن بعد أول تنزيل. التعرف يتطلب التقاط صوت النظام.", "モデルは約 42 MB、初回ダウンロード後にローカル保存。認識にはシステム音声の取得が必要です。", "모델은 약 42 MB이며 첫 다운로드 후 캐시됩니다. 인식에는 시스템 오디오 캡처가 필요합니다.", "模型約 42 MB，首次下載後本機快取；刪除後可重新下載。辨識需允許系統音訊被擷取。"],
        ["CacheFiles"] = ["缓存与临时文件", "Cache and temporary files", "Cache und temporäre Dateien", "Cache et fichiers temporaires", "Caché y archivos temporales", "الذاكرة المؤقتة والملفلات", "キャッシュと一時ファイル", "캐시 및 임시 파일", "快取與暫存檔"],
        ["ClearCache"] = ["一键清理缓存", "Clear cache", "Cache leeren", "Vider le cache", "Limpiar caché", "مسح الذاكرة المؤقتة", "キャッシュをクリア", "캐시 지우기", "一鍵清理快取"],
        ["PlayCoreFull"] = ["播放内核：libVLC 运行时（内含 FFmpeg 解码）", "Playback core: libVLC runtime (with FFmpeg)", "Wiedergabekern: libVLC-Laufzeit (mit FFmpeg)", "Noyau : runtime libVLC (avec FFmpeg)", "Núcleo: entorno libVLC (con FFmpeg)", "نواة التشغيل: وقت تشغيل libVLC (مع FFmpeg)", "再生コア：libVLC ランタイム（FFmpeg 内蔵）", "재생 코어: libVLC 런타임(FFmpeg 포함)", "播放核心：libVLC 執行環境（內含 FFmpeg 解碼）"],
        ["RedownloadComponents"] = ["重新下载组件", "Re-download components", "Komponenten erneut laden", "Retélécharger les composants", "Volver a descargar componentes", "إعادة تنزيل المكونات", "コンポーネントを再ダウンロード", "구성 요소 다시 다운로드", "重新下載元件"],
        // —— 补全：窗口标题 / 后台菜单 ——
        ["WindowTitle"] = ["飞火 DLAN 播放器", "FlyFire DLAN Player", "FlyFire DLAN Player", "FlyFire DLAN Player", "FlyFire DLAN Player", "FlyFire مشغل DLAN", "FlyFire DLAN プレーヤー", "FlyFire DLAN 플레이어", "飛火 DLAN 播放器"],
        ["AboutTitle"] = ["关于 FlyFire", "About FlyFire", "Über FlyFire", "À propos de FlyFire", "Acerca de FlyFire", "حول FlyFire", "FlyFire について", "FlyFire 정보", "關於 FlyFire"],
        ["HelpTitle"] = ["使用说明书", "User Manual", "Handbuch", "Guide d'utilisation", "Manual de uso", "دليل المستخدم", "使用説明書", "사용 설명서", "使用說明書"],
        ["SystemDefault"] = ["系统默认", "System default", "Systemstandard", "Par défaut du système", "Predeterminado del sistema", "افتراضي النظام", "システム既定", "시스템 기본값", "系統預設"],
        ["AudioSwitchedDefault"] = ["音频输出已切换为系统默认", "Audio output switched to system default", "Audioausgabe auf Systemstandard umgestellt", "Sortie audio passée au défaut du système", "Salida de audio cambiada al predeterminado", "تم تبديل إخراج الصوت إلى افتراضي النظام", "音声出力をシステム既定に切り替えました", "오디오 출력을 시스템 기본값으로 전환했습니다", "音訊輸出已切換為系統預設"],
        ["AudioSwitchedTo"] = ["音频输出：{0}", "Audio output: {0}", "Audioausgabe: {0}", "Sortie audio : {0}", "Salida de audio: {0}", "إخراج الصوت: {0}", "音声出力：{0}", "오디오 출력: {0}", "音訊輸出：{0}"],
        ["NoAudioDevices"] = ["未枚举到可选设备（使用系统默认）", "No devices found (using system default)", "Keine Geräte gefunden (Systemstandard)", "Aucun appareil détecté (défaut système)", "No se encontraron dispositivos (predeterminado)", "لم يتم العثور على أجهزة (افتراضي النظام)", "デバイスが見つかりません（システム既定を使用）", "장치를 찾을 수 없습니다 (시스템 기본값 사용)", "未列舉到可選裝置（使用系統預設）"],
        ["DiscoveringCast"] = ["正在发现可投屏设备…", "Discovering cast devices…", "Suche nach Übertragungsgeräten…", "Recherche d'appareils de diffusion…", "Buscando dispositivos de transmisión…", "جارٍ اكتشاف أجهزة البث…", "キャスト機器を検出中…", "캐스트 장치를 검색 중…", "正在發現可投屏裝置…"],
        ["NoCastDevices"] = ["未发现支持投屏的设备", "No cast-capable devices found", "Keine übertragungsfähigen Geräte gefunden", "Aucun appareil compatible avec la diffusion", "No se encontraron dispositivos compatibles", "لم يتم العثور على أجهزة تدعم البث", "キャスト対応デバイスが見つかりません", "캐스트 지원 장치가 없습니다", "未發現支援投屏的裝置"],

        // —— 补全：VM 状态文案 ——
        ["StatusNoDeviceYet"] = ["尚未发现共享设备", "No shared devices found yet", "Noch keine Freigabegeräte gefunden", "Aucun appareil de partage détecté", "Aún no se encontraron dispositivos", "لم يتم العثور على أجهزة مشاركة بعد", "共有デバイスがまだ見つかりません", "공유 장치가 아직 없습니다", "尚未發現共享裝置"],
        ["DlChecking"] = ["正在检查 libVLC 运行时…", "Checking libVLC runtime…", "Prüfe libVLC-Laufzeit…", "Vérification du runtime libVLC…", "Comprobando entorno libVLC…", "جارٍ فحص وقت تشغيل libVLC…", "libVLC ランタイムを確認中…", "libVLC 런타임 확인 중…", "正在檢查 libVLC 執行環境…"],
        ["DlVerifying"] = ["校验并解压中…", "Verifying and extracting…", "Prüfen und Entpacken…", "Vérification et extraction…", "Verificando y extrayendo…", "جارٍ التحقق والاستخراج…", "検証と展開中…", "검증 및 압축 해제 중…", "校驗並解壓中…"],
        ["DlProgress"] = ["已下载 {0}%{1}", "Downloaded {0}%{1}", "Heruntergeladen {0}%{1}", "Téléchargé {0}%{1}", "Descargado {0}%{1}", "تم التنزيل {0}%{1}", "ダウンロード済み {0}%{1}", "다운로드 {0}%{1}", "已下載 {0}%{1}"],
        ["DlFailed"] = ["下载失败", "Download failed", "Download fehlgeschlagen", "Échec du téléchargement", "Error de descarga", "فشل التنزيل", "ダウンロード失敗", "다운로드 실패", "下載失敗"],
        ["StatusRuntimeNotReady"] = ["播放组件未就绪", "Playback components not ready", "Wiedergabekomponenten nicht bereit", "Composants de lecture non prêts", "Componentes no listos", "مكونات التشغيل غير جاهزة", "再生コンポーネントが未準備", "재생 구성 요소가 준비되지 않음", "播放元件未就緒"],
        ["RuntimeNotReadyHint"] = ["播放组件未就绪，请检查网络后重试。", "Playback components not ready; check your network and retry.", "Komponenten nicht bereit. Netzwerk prüfen und erneut versuchen.", "Composants non prêts : vérifiez le réseau et réessayez.", "Componentes no listos; revise la red e intente de nuevo.", "مكونات التشغيل غير جاهزة، تحقق من الشبكة وأعد المحاولة.", "再生コンポーネントが未準備です。ネットワークを確認して再試行してください。", "재생 구성 요소가 준비되지 않았습니다. 네트워크를 확인하고 다시 시도하세요.", "播放元件未就緒，請檢查網路後重試。"],
        ["StatusDiscoveringDevices"] = ["正在发现局域网共享设备…", "Discovering LAN share devices…", "Suche nach LAN-Freigabegeräten…", "Recherche d'appareils partagés sur le LAN…", "Descubriendo dispositivos compartidos en LAN…", "جارٍ اكتشاف أجهزة المشاركة على الشبكة…", "LAN 共有デバイスを検出中…", "LAN 공유 장치를 검색 중…", "正在發現區域網路共享裝置…"],
        ["StatusDiscoverFail"] = ["设备发现失败：{0}", "Device discovery failed: {0}", "Geräteerkennung fehlgeschlagen: {0}", "Échec de la découverte : {0}", "Error al descubrir dispositivos: {0}", "فشل اكتشاف الأجهزة: {0}", "デバイス検出に失敗：{0}", "장치 검색 실패: {0}", "裝置發現失敗：{0}"],
        ["StatusNoBrowseService"] = ["该设备未提供共享服务，无法浏览内容", "This device offers no sharing service; content cannot be browsed", "Dieses Gerät bietet keinen Freigabedienst; Inhalte nicht durchsuchbar", "Cet appareil n'offre aucun service de partage ; contenu non consultable", "Este dispositivo no ofrece servicio de compartir; no se puede explorar", "هذا الجهاز لا يوفر خدمة مشاركة، لا يمكن تصفح المحتوى", "このデバイスは共有サービスを提供していないため参照できません", "이 장치는 공유 서비스가 없어 탐색할 수 없습니다", "該裝置未提供共享服務，無法瀏覽內容"],
        ["StatusReadingShare"] = ["正在读取共享内容", "Reading shared content", "Lese Freigaben…", "Lecture du contenu partagé", "Leyendo contenido compartido", "جارٍ قراءة المحتوى المشترك", "共有内容を読み取り中", "공유 내용을 읽는 중", "正在讀取共享內容"],
        ["StatusEnterUrl"] = ["请先输入视频直链或网页地址", "Enter a video URL or web page address first", "Zuerst Video-URL oder Webadresse eingeben", "Saisissez d'abord une URL vidéo ou une adresse web", "Ingrese primero una URL de vídeo o dirección web", "أدخل أولاً رابط فيديو أو عنوان صفحة ويب", "先に動画の直リンクまたは Web アドレスを入力してください", "먼저 동영상 주소 또는 웹 주소를 입력하세요", "請先輸入影片直鏈或網頁位址"],
        ["StatusParsingUrl"] = ["正在解析地址…", "Resolving address…", "Adresse wird aufgelöst…", "Résolution de l'adresse…", "Resolviendo dirección…", "جارٍ حل العنوان…", "アドレスを解析中…", "주소를 분석 중…", "正在解析位址…"],
        ["StatusNoParsedUrl"] = ["未解析到可播放地址", "No playable address resolved", "Keine abspielbare Adresse gefunden", "Aucune adresse lisible trouvée", "No se resolvió una dirección reproducible", "لم يتم العثور على عنوان قابل للتشغيل", "再生可能なアドレスが見つかりません", "재생 가능한 주소를 찾지 못했습니다", "未解析到可播放位址"],
        ["StatusFoundVideos"] = ["页面中发现 {0} 个视频，请在候选列表中选择", "Found {0} videos on the page; please pick one from the list", "{0} Videos auf der Seite gefunden, bitte aus der Liste wählen", "{0} vidéos trouvées ; choisissez dans la liste", "Se encontraron {0} vídeos; elija uno de la lista", "تم العثور على {0} فيديوهات، اختر من القائمة", "ページ内に {0} 件の動画があります。一覧から選択してください", "페이지에서 {0}개의 동영상을 찾았습니다. 목록에서 선택하세요", "頁面中發現 {0} 個影片，請在候選清單中選擇"],
        ["StatusParseFail"] = ["解析地址失败：{0}", "Failed to resolve address: {0}", "Adresse konnte nicht aufgelöst werden: {0}", "Échec de résolution : {0}", "Error al resolver la dirección: {0}", "فشل حل العنوان: {0}", "アドレスの解析に失敗：{0}", "주소 분석 실패: {0}", "解析位址失敗：{0}"],
        ["StatusNoSwitchContent"] = ["当前播放源没有可切换的内容", "No switchable content in the current source", "Kein wechselbarer Inhalt in der aktuellen Quelle", "Aucun contenu permutable dans la source actuelle", "No hay contenido conmutables en la fuente actual", "لا يوجد محتوى قابل للتبديل في المصدر الحالي", "現在の再生元に切り替え可能な内容がありません", "현재 재생 소스에 전환할 내용이 없습니다", "目前播放源沒有可切換的內容"],
        ["StatusSingleFile"] = ["当前为单文件播放，没有上一条/下一条", "Single-file playback: no previous/next item", "Einzeldatei-Wiedergabe: kein vorheriges/nächstes Element", "Lecture d'un seul fichier : pas de précédent/suivant", "Reproducción de un archivo: no hay anterior/siguiente", "تشغيل ملف واحد، لا يوجد سابق/تالي", "単一ファイル再生のため前後がありません", "단일 파일 재생이므로 이전/다음이 없습니다", "目前為單檔播放，沒有上一條/下一條"],
        ["StatusFirstItem"] = ["已是第一条", "Already the first item", "Bereits das erste Element", "Déjà le premier élément", "Ya es el primero", "هذا هو الأول", "最初の項目です", "첫 번째 항목입니다", "已是第一筆"],
        ["StatusLastItem"] = ["已是最后一条", "Already the last item", "Bereits das letzte Element", "Déjà le dernier élément", "Ya es el último", "هذا هو الأخير", "最後の項目です", "마지막 항목입니다", "已是最後一筆"],
        ["StatusSingleReplay"] = ["单曲循环：重播 {0}", "Single loop: replaying {0}", "Einzelstück-Wiederholung: {0}", "Répétition : {0}", "Repetir uno: {0}", "تكرار مقطع واحد: {0}", "単曲ループ：{0} を再再生", "한 곡 반복: {0} 재생", "單曲循環：重播 {0}"],
        ["StatusPlayDone"] = ["播放完毕", "Playback finished", "Wiedergabe beendet", "Lecture terminée", "Reproducción finalizada", "انتهى التشغيل", "再生が完了しました", "재생이 완료되었습니다", "播放完畢"],
        ["StatusAlreadyInList"] = ["播放列表中已有：{0}", "Already in playlist: {0}", "Bereits in der Liste: {0}", "Déjà dans la liste : {0}", "Ya está en la lista: {0}", "موجود بالفعل في القائمة: {0}", "プレイリストに既にあります：{0}", "재생 목록에 이미 있음: {0}", "播放清單中已有：{0}"],
        ["StatusClearConfirm"] = ["再点一次「确认清空」才生效（5 秒内有效）", "Click Confirm Clear again to apply (valid for 5 s)", "Erneut „Leeren bestätigen“ klicken (5 Sekunden gültig)", "Cliquez encore sur Confirmer (valable 5 s)", "Haga clic en Confirmar de nuevo (válido 5 s)", "انقر على تأكيد المسح مرة أخرى (صالح 5 ثوانٍ)", "「クリア確認」をもう一度クリック（5 秒有効）", "'비우기 확인'을 한 번 더 누르세요 (5초 유효)", "再點一次「確認清空」才生效（5 秒內有效）"],
        ["StatusDecodeSaved"] = ["解码设置已保存，播放组件就绪后生效", "Decode settings saved; applies when playback components are ready", "Dekodiereinstellungen gespeichert, wirken nach Bereitstellung der Komponenten", "Réglages enregistrés ; appliqués quand les composants sont prêts", "Ajustes guardados; se aplican cuando los componentes estén listos", "تم حفظ إعدادات فك الترميز، وتسري بعد تجهيز المكونات", "デコード設定を保存しました。コンポーネント準備後に反映されます", "디코딩 설정이 저장되었습니다. 구성 요소 준비 후 적용됩니다", "解碼設定已儲存，播放元件就緒後生效"],
        ["StatusDecodeSwitched"] = ["解码器已切换并继续播放：{0}", "Decoder switched, playback continues: {0}", "Dekoder gewechselt, Wiedergabe läuft weiter: {0}", "Décodeur changé, lecture poursuivie : {0}", "Decodificador cambiado, continúa: {0}", "تم تبديل وحدة فك الترميز ومتابعة التشغيل: {0}", "デコーダーを切り替えて再生を継続：{0}", "디코더를 전환하고 재생 계속: {0}", "解碼器已切換並繼續播放：{0}"],
        ["StatusDecodeApplied"] = ["解码设置已生效：{0}", "Decode settings applied: {0}", "Dekodiereinstellungen wirken: {0}", "Réglages appliqués : {0}", "Ajustes aplicados: {0}", "تم تطبيق إعدادات فك الترميز: {0}", "デコード設定が反映されました：{0}", "디코딩 설정이 적용되었습니다: {0}", "解碼設定已生效：{0}"],
        ["StatusNetworkSaved"] = ["网络设置已保存：发现 {0}s · SOAP {1}s · 每页 {2} 项", "Network settings saved: discovery {0}s · SOAP {1}s · {2} per page", "Netzwerkeinstellungen gespeichert: Erkennung {0}s · SOAP {1}s · {2} pro Seite", "Réglages réseau enregistrés : découverte {0}s · SOAP {1}s · {2}/page", "Ajustes guardados: descubrimiento {0}s · SOAP {1}s · {2} por página", "تم حفظ إعدادات الشبكة: اكتشاف {0}ث · SOAP {1}ث · {2} لكل صفحة", "ネットワーク設定を保存：検出 {0}秒 · SOAP {1}秒 · 每頁 {2} 件", "네트워크 설정 저장: 검색 {0}초 · SOAP {1}초 · 페이지당 {2}개", "網路設定已儲存：發現 {0}秒 · SOAP {1}秒 · 每頁 {2} 筆"],
        ["StatusSubtitleSaved"] = ["字幕设置已保存：字号 {0} · {1} · {2}", "Subtitle settings saved: size {0} · {1} · {2}", "Untertiteleinstellungen gespeichert: Größe {0} · {1} · {2}", "Réglages sous-titres enregistrés : taille {0} · {1} · {2}", "Ajustes guardados: tamaño {0} · {1} · {2}", "تم حفظ إعدادات الترجمة: حجم {0} · {1} · {2}", "字幕設定を保存：サイズ {0} · {1} · {2}", "자막 설정 저장: 크기 {0} · {1} · {2}", "字幕設定已儲存：字級 {0} · {1} · {2}"],
        ["PosTop"] = ["顶部", "top", "oben", "haut", "arriba", "أعلى", "上部", "위", "頂部"],
        ["PosBottom"] = ["底部", "bottom", "unten", "bas", "abajo", "أسفل", "下部", "아래", "底部"],
        ["PartialOn"] = ["显示临时结果", "show interim results", "Zwischenergebnisse anzeigen", "résultats intermédiaires", "mostrar parciales", "إظهار النتائج المؤقتة", "途中結果を表示", "중간 결과 표시", "顯示暫時結果"],
        ["PartialOff"] = ["仅最终文本", "final text only", "nur Endergebnis", "texte final uniquement", "solo texto final", "النص النهائي فقط", "確定文のみ", "확정 문장만", "僅最終文字"],
        ["StatusModelDownloadFail"] = ["字幕模型下载失败", "Subtitle model download failed", "Untertitelmodell-Download fehlgeschlagen", "Échec du téléchargement du modèle", "Error al descargar el modelo", "فشل تنزيل نموذج الترجمة", "字幕モデルのダウンロードに失敗", "자막 모델 다운로드 실패", "字幕模型下載失敗"],
        ["StatusDecodeInfo"] = ["解码：{0} · 显卡：{1}", "Decode: {0} · GPU: {1}", "Dekodierung: {0} · GPU: {1}", "Décodage : {0} · GPU : {1}", "Decodificación: {0} · GPU: {1}", "فك الترميز: {0} · بطاقة الرسوميات: {1}", "デコード：{0} · GPU：{1}", "디코딩: {0} · GPU: {1}", "解碼：{0} · 顯示卡：{1}"],
        ["StatusRate"] = ["播放速度：{0}×", "Playback speed: {0}×", "Wiedergabegeschwindigkeit: {0}×", "Vitesse : {0}×", "Velocidad: {0}×", "سرعة التشغيل: {0}×", "再生速度：{0}×", "재생 속도: {0}×", "播放速度：{0}×"],
        ["StatusSubtitleOffShort"] = ["已关闭", "Off", "Aus", "Désactivés", "Desactivados", "معطل", "オフ", "꺼짐", "已關閉"],
        ["StatusPreparingModel"] = ["正在准备字幕模型…", "Preparing subtitle model…", "Untertitelmodell wird vorbereitet…", "Préparation du modèle…", "Preparando modelo…", "جارٍ تجهيز نموذج الترجمة…", "字幕モデルを準備中…", "자막 모델 준비 중…", "正在準備字幕模型…"],
        ["StatusModelNotReady"] = ["字幕模型未就绪", "Subtitle model not ready", "Untertitelmodell nicht bereit", "Modèle non prêt", "Modelo no listo", "نموذج الترجمة غير جاهز", "字幕モデルが未準備", "자막 모델이 준비되지 않음", "字幕模型未就緒"],
        ["StatusStartFail"] = ["启动失败", "Failed to start", "Start fehlgeschlagen", "Échec du démarrage", "Error al iniciar", "فشل التشغيل", "起動に失敗", "시작 실패", "啟動失敗"],
        ["StatusCastUnsupported"] = ["该设备不支持投屏", "This device does not support casting", "Dieses Gerät unterstützt keine Übertragung", "Cet appareil ne prend pas en charge la diffusion", "Este dispositivo no admite transmisión", "هذا الجهاز لا يدعم البث", "このデバイスはキャスト非対応です", "이 장치는 캐스트를 지원하지 않습니다", "該裝置不支援投屏"],
        ["StatusCastNoMedia"] = ["请先选择要投屏的媒体", "Select media to cast first", "Zuerst Medien zum Übertragen wählen", "Choisissez d'abord le média à diffuser", "Seleccione primero el medio a transmitir", "اختر الوسيط المراد بثه أولاً", "キャストするメディアを先に選択してください", "캐스팅할 미디어를 먼저 선택하세요", "請先選擇要投屏的媒體"],
        ["StatusCastingTo"] = ["正在投屏到 {0}…", "Casting to {0}…", "Übertragung an {0}…", "Diffusion vers {0}…", "Transmitiendo a {0}…", "جارٍ البث إلى {0}…", "{0} へキャスト中…", "{0}에 캐스팅 중…", "正在投屏到 {0}…"],
        ["StatusPreparingCast"] = ["正在准备投屏内容（从当前播放点切片）…", "Preparing cast content (slicing from current position)…", "Übertragungsinhalt wird vorbereitet (ab aktueller Position)…", "Préparation du contenu (depuis la position actuelle)…", "Preparando contenido (desde la posición actual)…", "جارٍ تجهيز محتوى البث (من الموضع الحالي)…", "キャスト内容を準備中（現在位置からスライス）…", "캐스팅 콘텐츠 준비 중 (현재 위치에서 분할)…", "正在準備投屏內容（從目前播放點切片）…"],
        ["StatusCastFail"] = ["投屏失败：{0}", "Casting failed: {0}", "Übertragung fehlgeschlagen: {0}", "Échec de la diffusion : {0}", "Error de transmisión: {0}", "فشل البث: {0}", "キャストに失敗：{0}", "캐스팅 실패: {0}", "投屏失敗：{0}"],
        ["StatusCastActionFail"] = ["投屏{0}失败，可重试（{1}/3）", "Cast {0} failed, retry possible ({1}/3)", "Übertragung {0} fehlgeschlagen, erneut versuchen ({1}/3)", "Diffusion {0} échouée, réessayez ({1}/3)", "Transmisión {0} fallida, reintente ({1}/3)", "فشل البث {0}، يمكن إعادة المحاولة ({1}/3)", "キャスト{0}に失敗、再試行可能（{1}/3）", "캐스트 {0} 실패, 다시 시도 가능 ({1}/3)", "投屏{0}失敗，可重試（{1}/3）"],
        ["CastActionPause"] = ["暂停", "pause", "Pause", "pause", "pausa", "إيقاف", "一時停止", "일시정지", "暫停"],
        ["CastActionResume"] = ["继续", "resume", "Fortsetzen", "reprise", "reanudar", "استئناف", "再開", "재개", "繼續"],
        ["CastActionSeek"] = ["跳转", "seek", "Springen", "saut", "saltar", "قفز", "シーク", "탐색", "跳轉"],
        ["StatusCastStopped"] = ["已停止投屏", "Casting stopped", "Übertragung gestoppt", "Diffusion arrêtée", "Transmisión detenida", "تم إيقاف البث", "キャストを停止しました", "캐스팅이 중지되었습니다", "已停止投屏"],
        ["StatusLocalMutedCast"] = ["本地已静音，投屏继续", "Local audio muted, casting continues", "Lokal stumm, Übertragung läuft weiter", "Audio local coupé, diffusion en cours", "Audio local silenciado, transmisión continúa", "الصوت المحلي مكتوم والبث مستمر", "ローカルをミュート、キャストは継続", "로컬 음소거, 캐스팅 계속", "本機已靜音，投屏繼續"],
        ["StatusLocalSoundCast"] = ["本地声音已打开，投屏继续", "Local sound on, casting continues", "Lokaler Ton an, Übertragung läuft weiter", "Audio local activé, diffusion en cours", "Audio local activado, transmisión continúa", "الصوت المحلي مشغّل والبث مستمر", "ローカル音声をオン、キャストは継続", "로컬 소리 켜짐, 캐스팅 계속", "本機聲音已開啟，投屏繼續"],
        ["StatusCacheCleared"] = ["已清理缓存 {0} MB", "Cleared cache {0} MB", "Cache geleert: {0} MB", "Cache vidé : {0} Mo", "Caché limpiado: {0} MB", "تم مسح الذاكرة المؤقتة {0} ميغابايت", "キャッシュをクリアしました {0} MB", "캐시 {0}MB를 지웠습니다", "已清理快取 {0} MB"],

        // —— 补全：服务层 UI 状态 ——
        ["SubSourceVosk"] = ["Vosk 官方（alphacephei）", "Vosk official (alphacephei)", "Vosk offiziell (alphacephei)", "Vosk officiel (alphacephei)", "Vosk oficial (alphacephei)", "Vosk الرسمي (alphacephei)", "Vosk 公式（alphacephei）", "Vosk 공식 (alphacephei)", "Vosk 官方（alphacephei）"],
        ["SubNotInit"] = ["未初始化", "Not initialized", "Nicht initialisiert", "Non initialisé", "No inicializado", "غير مهيأ", "未初期化", "초기화되지 않음", "未初始化"],
        ["SubModelReady"] = ["模型就绪：{0}", "Model ready: {0}", "Modell bereit: {0}", "Modèle prêt : {0}", "Modelo listo: {0}", "النموذج جاهز: {0}", "モデル準備完了：{0}", "모델 준비됨: {0}", "模型就緒：{0}"],
        ["SubDownloading"] = ["正在下载 AI 字幕中文模型…", "Downloading Chinese AI subtitle model…", "Chinesisches KI-Untertitelmodell wird geladen…", "Téléchargement du modèle chinois…", "Descargando modelo chino…", "جارٍ تنزيل نموذج الترجمة الصيني…", "中国語 AI 字幕モデルをダウンロード中…", "중국어 AI 자막 모델 다운로드 중…", "正在下載 AI 字幕中文模型…"],
        ["SubDownloadingFrom"] = ["正在从 {0} 下载字幕模型…", "Downloading subtitle model from {0}…", "Untertitelmodell von {0} wird geladen…", "Téléchargement du modèle depuis {0}…", "Descargando modelo desde {0}…", "جارٍ تنزيل النموذج من {0}…", "{0} から字幕モデルをダウンロード中…", "{0}에서 자막 모델 다운로드 중…", "正在從 {0} 下載字幕模型…"],
        ["SubSizeAbnormal"] = ["模型文件大小异常（{0} MB）。", "Abnormal model file size ({0} MB).", "Ungewöhnliche Modellgröße ({0} MB).", "Taille du modèle anormale ({0} Mo).", "Tamaño de modelo anormal ({0} MB).", "حجم ملف النموذج غير طبيعي ({0} ميغابايت).", "モデルサイズが異常です（{0} MB）。", "모델 파일 크기가 비정상입니다 ({0} MB).", "模型檔案大小異常（{0} MB）。"],
        ["SubVerifying"] = ["字幕模型下载完成，正在校验…", "Subtitle model downloaded, verifying…", "Modell heruntergeladen, wird geprüft…", "Modèle téléchargé, vérification…", "Modelo descargado, verificando…", "تم تنزيل النموذج، جارٍ التحقق…", "字幕モデルのダウンロード完了、検証中…", "자막 모델 다운로드 완료, 검증 중…", "字幕模型下載完成，正在校驗…"],
        ["SubExtracting"] = ["字幕模型校验通过，正在解压…", "Subtitle model verified, extracting…", "Modell geprüft, wird entpackt…", "Modèle vérifié, extraction…", "Modelo verificado, extrayendo…", "تم التحقق من النموذج، جارٍ الاستخراج…", "字幕モデルの検証完了、展開中…", "자막 모델 검증 완료, 압축 해제 중…", "字幕模型校驗通過，正在解壓…"],
        ["SubNoDir"] = ["解压完成但未找到 Vosk 模型目录。", "Extracted but Vosk model folder not found.", "Entpackt, aber Vosk-Modellordner nicht gefunden.", "Extrait mais dossier du modèle Vosk introuvable.", "Extraído pero no se encontró la carpeta del modelo.", "تم الاستخراج لكن لم يتم العثور على مجلد النموذج.", "展開しましたが Vosk モデルフォルダーが見つかりません。", "압축 해제했지만 Vosk 모델 폴더를 찾지 못했습니다.", "解壓完成但未找到 Vosk 模型目錄。"],
        ["SubReady"] = ["字幕模型已就绪", "Subtitle model ready", "Untertitelmodell bereit", "Modèle de sous-titres prêt", "Modelo de subtítulos listo", "نموذج الترجمة جاهز", "字幕モデルが準備完了", "자막 모델이 준비되었습니다", "字幕模型已就緒"],
        ["SubSourceFail"] = ["{0} 下载失败，正在切换下一个源…", "Download from {0} failed, switching source…", "Download von {0} fehlgeschlagen, nächste Quelle…", "Échec depuis {0}, source suivante…", "Falló {0}, cambiando de fuente…", "فشل التنزيل من {0}، جارٍ التبديل…", "{0} のダウンロードに失敗、次のソースへ…", "{0} 다운로드 실패, 다음 소스로 전환…", "{0} 下載失敗，正在切換下一個源…"],
        ["SubUnavailable"] = ["字幕模型不可用：{0}", "Subtitle model unavailable: {0}", "Untertitelmodell nicht verfügbar: {0}", "Modèle indisponible : {0}", "Modelo no disponible: {0}", "نموذج الترجمة غير متاح: {0}", "字幕モデルを使用できません：{0}", "자막 모델을 사용할 수 없습니다: {0}", "字幕模型不可用：{0}"],
        ["SubAllFail"] = ["所有源均失败", "All sources failed", "Alle Quellen fehlgeschlagen", "Toutes les sources ont échoué", "Todas las fuentes fallaron", "فشلت جميع المصادر", "すべてのソースが失敗", "모든 소스가 실패했습니다", "所有來源均失敗"],
        ["SubNotReady"] = ["字幕模型未就绪，请先下载模型", "Subtitle model not ready; download it first", "Modell nicht bereit, bitte zuerst herunterladen", "Modèle non prêt, téléchargez-le d'abord", "Modelo no listo; descárguelo primero", "النموذج غير جاهز، نزّله أولاً", "字幕モデルが未準備です。先にダウンロードしてください", "자막 모델이 준비되지 않았습니다. 먼저 다운로드하세요", "字幕模型未就緒，請先下載模型"],
        ["SubRecognizing"] = ["字幕识别中（系统音频）", "Recognizing subtitles (system audio)", "Untertitel-Erkennung läuft (Systemaudio)", "Reconnaissance en cours (audio système)", "Reconociendo (audio del sistema)", "جارٍ التعرف على الترجمة (صوت النظام)", "字幕認識中（システム音声）", "자막 인식 중 (시스템 오디오)", "字幕辨識中（系統音訊）"],
        ["SubStartFail"] = ["启动字幕失败：{0}", "Failed to start subtitles: {0}", "Untertitelstart fehlgeschlagen: {0}", "Échec du démarrage des sous-titres : {0}", "Error al iniciar subtítulos: {0}", "فشل بدء الترجمة: {0}", "字幕の起動に失敗：{0}", "자막 시작 실패: {0}", "啟動字幕失敗：{0}"],
        ["SubStopped"] = ["字幕已停止", "Subtitles stopped", "Untertitel gestoppt", "Sous-titres arrêtés", "Subtítulos detenidos", "تم إيقاف الترجمة", "字幕を停止しました", "자막이 중지되었습니다", "字幕已停止"],
        ["SubDeleted"] = ["模型已删除，可重新下载", "Model deleted; you can download it again", "Modell gelöscht, erneut ladbar", "Modèle supprimé, retéléchargeable", "Modelo eliminado; puede descargarlo de nuevo", "تم حذف النموذج، يمكن إعادة تنزيله", "モデルを削除しました。再ダウンロードできます", "모델이 삭제되었습니다. 다시 다운로드할 수 있습니다", "模型已刪除，可重新下載"],
        ["SubDeleteFail"] = ["删除模型失败：{0}", "Failed to delete model: {0}", "Modell löschen fehlgeschlagen: {0}", "Échec de suppression du modèle : {0}", "Error al eliminar el modelo: {0}", "فشل حذف النموذج: {0}", "モデルの削除に失敗：{0}", "모델 삭제 실패: {0}", "刪除模型失敗：{0}"],
        ["RtSourceHuawei"] = ["华为云镜像（国内）", "Huawei Cloud mirror (China)", "Huawei-Cloud-Spiegel (China)", "Miroir Huawei Cloud (Chine)", "Espejo Huawei Cloud (China)", "مرآة Huawei Cloud (الصين)", "Huawei Cloud ミラー（中国）", "Huawei Cloud 미러 (중국)", "華為雲鏡像（國內）"],
        ["RtSourceAliyun"] = ["阿里云镜像（国内）", "Aliyun mirror (China)", "Aliyun-Spiegel (China)", "Miroir Aliyun (Chine)", "Espejo Aliyun (China)", "مرآة Aliyun (الصين)", "Aliyun ミラー（中国）", "Aliyun 미러 (중국)", "阿里雲鏡像（國內）"],
        ["RtSourceCdn"] = ["VideoLAN 官方 CDN（国外）", "VideoLAN official CDN (global)", "VideoLAN offizielles CDN (international)", "CDN officiel VideoLAN (international)", "CDN oficial de VideoLAN (global)", "CDN الرسمي لـ VideoLAN (عالمي)", "VideoLAN 公式 CDN（海外）", "VideoLAN 공식 CDN (해외)", "VideoLAN 官方 CDN（國外）"],
        ["RtSourceOfficial"] = ["VideoLAN 官方源（国外）", "VideoLAN official source (global)", "VideoLAN offizielle Quelle (international)", "Source officielle VideoLAN (international)", "Fuente oficial de VideoLAN (global)", "المصدر الرسمي لـ VideoLAN (عالمي)", "VideoLAN 公式ソース（海外）", "VideoLAN 공식 소스 (해외)", "VideoLAN 官方源（國外）"],
        ["RtDownloading"] = ["正在从 {0} 下载 libVLC 运行时…", "Downloading libVLC runtime from {0}…", "libVLC-Laufzeit von {0} wird geladen…", "Téléchargement du runtime libVLC depuis {0}…", "Descargando entorno libVLC desde {0}…", "جارٍ تنزيل وقت تشغيل libVLC من {0}…", "{0} から libVLC ランタイムをダウンロード中…", "{0}에서 libVLC 런타임 다운로드 중…", "正在從 {0} 下載 libVLC 執行環境…"],
        ["RtSizeAbnormal"] = ["下载文件大小异常（{0} MB），尝试下一个源。", "Abnormal download size ({0} MB), trying next source.", "Ungewöhnliche Downloadgröße ({0} MB), nächste Quelle.", "Taille anormale ({0} Mo), source suivante.", "Tamaño anormal ({0} MB), probando otra fuente.", "حجم التنزيل غير طبيعي ({0} ميغابايت)، جارٍ المصدر التالي.", "ダウンロードサイズが異常（{0} MB）、次のソースを試します。", "다운로드 크기가 비정상 ({0} MB), 다음 소스를 시도합니다.", "下載檔案大小異常（{0} MB），嘗試下一個源。"],
        ["RtVerifying"] = ["下载完成，正在校验文件完整性…", "Download complete, verifying integrity…", "Download abgeschlossen, Integrität wird geprüft…", "Téléchargement terminé, vérification de l'intégrité…", "Descarga completa, verificando integridad…", "اكتمل التنزيل، جارٍ التحقق من السلامة…", "ダウンロード完了、完全性を検証中…", "다운로드 완료, 무결성 검증 중…", "下載完成，正在校驗檔案完整性…"],
        ["RtExtracting"] = ["校验通过，正在解压播放组件…", "Verified, extracting playback components…", "Prüfung erfolgreich, Komponenten werden entpackt…", "Vérification OK, extraction des composants…", "Verificado, extrayendo componentes…", "تم التحقق، جارٍ استخراج المكونات…", "検証完了、再生コンポーネントを展開中…", "검증 완료, 재생 구성 요소 압축 해제 중…", "校驗通過，正在解壓播放元件…"],
        ["RtNoDll"] = ["解压完成但未找到 libvlc.dll。", "Extracted but libvlc.dll not found.", "Entpackt, aber libvlc.dll nicht gefunden.", "Extrait mais libvlc.dll introuvable.", "Extraído pero no se encontró libvlc.dll.", "تم الاستخراج لكن لم يتم العثور على libvlc.dll.", "展開しましたが libvlc.dll が見つかりません。", "압축 해제했지만 libvlc.dll을 찾지 못했습니다.", "解壓完成但未找到 libvlc.dll。"],
        ["RtReady"] = ["播放组件已就绪", "Playback components ready", "Wiedergabekomponenten bereit", "Composants de lecture prêts", "Componentes listos", "مكونات التشغيل جاهزة", "再生コンポーネントが準備完了", "재생 구성 요소가 준비되었습니다", "播放元件已就緒"],
        ["RtSourceFail"] = ["{0} 下载失败，正在切换下一个源…", "Download from {0} failed, switching source…", "Download von {0} fehlgeschlagen, nächste Quelle…", "Échec depuis {0}, source suivante…", "Falló {0}, cambiando de fuente…", "فشل التنزيل من {0}، جارٍ التبديل…", "{0} のダウンロードに失敗、次のソースへ…", "{0} 다운로드 실패, 다음 소스로 전환…", "{0} 下載失敗，正在切換下一個源…"],
        ["RtAllFail"] = ["所有下载源均不可用，请检查网络后重试。", "All download sources unavailable; check network and retry.", "Keine Downloadquelle verfügbar, Netzwerk prüfen und erneut versuchen.", "Aucune source disponible, vérifiez le réseau et réessayez.", "No hay fuentes disponibles; revise la red e intente de nuevo.", "لا توجد مصادر متاحة، تحقق من الشبكة وأعد المحاولة.", "ダウンロードソースがすべて利用できません。ネットワークを確認して再試行してください。", "사용 가능한 다운로드 소스가 없습니다. 네트워크를 확인하고 다시 시도하세요.", "所有下載源均不可用，請檢查網路後重試。"],
        ["RtTesting"] = ["正在测试下载线路，自动选择最快的源…", "Testing download routes, selecting the fastest source…", "Teste Downloadrouten, wähle schnellste Quelle…", "Test des routes, sélection de la source la plus rapide…", "Probando rutas, eligiendo la fuente más rápida…", "جارٍ اختبار المسارات واختيار الأسرع…", "ダウンロード回線を测试中、最速のソースを選択します…", "다운로드 경로를 테스트하여 가장 빠른 소스를 선택 중…", "正在測試下載線路，自動選擇最快的源…"],
        ["BrowseNoContentDir"] = ["该设备没有提供 ContentDirectory 服务，无法浏览共享。", "This device offers no ContentDirectory service; shares cannot be browsed.", "Dieses Gerät bietet keinen ContentDirectory-Dienst; Freigaben nicht durchsuchbar.", "Cet appareil n'offre pas le service ContentDirectory ; partages non consultables.", "Este dispositivo no ofrece ContentDirectory; no se pueden explorar recursos.", "هذا الجهاز لا يوفر خدمة ContentDirectory، لا يمكن تصفح المشاركة.", "このデバイスは ContentDirectory サービスを提供していないため共有を参照できません。", "이 장치는 ContentDirectory 서비스가 없어 공유를 탐색할 수 없습니다.", "該裝置未提供 ContentDirectory 服務，無法瀏覽共享。"],
        ["BrowseFailStatus"] = ["浏览共享失败：设备返回 {0} {1}", "Share browsing failed: device returned {0} {1}", "Freigaben konnten nicht gelesen werden: Gerät meldete {0} {1}", "Échec de navigation : l'appareil a renvoyé {0} {1}", "Error al explorar: el dispositivo devolvió {0} {1}", "فشل تصفح المشاركة: الجهاز أعاد {0} {1}", "共有の参照に失敗：デバイスが {0} {1} を返しました", "공유 탐색 실패: 장치가 {0} {1}를 반환했습니다", "瀏覽共享失敗：裝置返回 {0} {1}"],
        ["BrowseInvalidResult"] = ["设备返回的共享结果为空或格式不合法。", "The device returned an empty or invalid share result.", "Das Gerät lieferte ein leeres oder ungültiges Ergebnis.", "L'appareil a renvoyé un résultat vide ou invalide.", "El dispositivo devolvió un resultado vacío o inválido.", "الجهاز أعاد نتيجة مشاركة فارغة أو غير صالحة.", "デバイスが空または不正な共有結果を返しました。", "장치가 비었거나 잘못된 공유 결과를 반환했습니다.", "裝置返回的共享結果為空或格式不合法。"],
        ["UnnamedFolder"] = ["未命名文件夹", "Unnamed folder", "Unbenannter Ordner", "Dossier sans nom", "Carpeta sin nombre", "مجلد بدون اسم", "名前のないフォルダー", "이름 없는 폴더", "未命名資料夾"],
        ["ItemFolder"] = ["文件夹", "Folder", "Ordner", "Dossier", "Carpeta", "مجلد", "フォルダー", "폴더", "資料夾"],
        ["ItemVideo"] = ["视频", "Video", "Video", "Vidéo", "Vídeo", "فيديو", "動画", "동영상", "影片"],
        ["ItemAudio"] = ["音频", "Audio", "Audio", "Audio", "Audio", "صوت", "音声", "오디오", "音訊"],
        ["ItemImage"] = ["图片", "Image", "Bild", "Image", "Imagen", "صورة", "画像", "이미지", "圖片"],
        ["ItemMedia"] = ["媒体", "Media", "Medium", "Média", "Multimedia", "وسيط", "メディア", "미디어", "媒體"],
        ["CastNoAvTransport"] = ["该设备没有提供 AVTransport 服务，无法投屏。", "This device offers no AVTransport service; casting unavailable.", "Dieses Gerät bietet keinen AVTransport-Dienst; keine Übertragung möglich.", "Cet appareil n'offre pas AVTransport ; diffusion impossible.", "Este dispositivo no ofrece AVTransport; no se puede transmitir.", "هذا الجهاز لا يوفر خدمة AVTransport، لا يمكن البث.", "このデバイスは AVTransport サービスを提供していないためキャストできません。", "이 장치는 AVTransport 서비스가 없어 캐스팅할 수 없습니다.", "該裝置未提供 AVTransport 服務，無法投屏。"],
        ["CastNoUrl"] = ["该媒体没有可投屏的网络地址。", "This media has no castable network address.", "Dieses Medium hat keine übertragbare Netzwerkadresse.", "Ce média n'a pas d'adresse réseau diffusable.", "Este medio no tiene dirección de red transmisible.", "هذا الوسيط ليس له عنوان شبكة قابل للبث.", "このメディアにはキャスト可能なネットワークアドレスがありません。", "이 미디어에는 캐스팅 가능한 네트워크 주소가 없습니다.", "該媒體沒有可投屏的網路位址。"],
        ["CastStatusFail"] = ["投屏失败：设备返回 {0} {1}", "Casting failed: device returned {0} {1}", "Übertragung fehlgeschlagen: Gerät meldete {0} {1}", "Échec de diffusion : l'appareil a renvoyé {0} {1}", "Error de transmisión: el dispositivo devolvió {0} {1}", "فشل البث: الجهاز أعاد {0} {1}", "キャストに失敗：デバイスが {0} {1} を返しました", "캐스팅 실패: 장치가 {0} {1}를 반환했습니다", "投屏失敗：裝置返回 {0} {1}"],
        ["CastRejected"] = ["投屏被设备拒绝：{0}", "Casting rejected by device: {0}", "Übertragung vom Gerät abgelehnt: {0}", "Diffusion refusée par l'appareil : {0}", "Transmisión rechazada por el dispositivo: {0}", "البث مرفوض من الجهاز: {0}", "キャストがデバイスに拒否されました：{0}", "장치가 캐스팅을 거부했습니다: {0}", "投屏被裝置拒絕：{0}"],
        ["CastSoapFault"] = ["设备返回 SOAP Fault", "Device returned a SOAP fault", "Gerät meldete SOAP-Fehler", "L'appareil a renvoyé un défaut SOAP", "El dispositivo devolvió un error SOAP", "الجهاز أعاد خطأ SOAP", "デバイスが SOAP Fault を返しました", "장치가 SOAP 오류를 반환했습니다", "裝置返回 SOAP Fault"],
        ["OpenMediaTitle"] = ["打开本地媒体文件", "Open local media file", "Lokale Medien datei öffnen", "Ouvrir un fichier multimédia local", "Abrir archivo multimedia local", "فتح ملف وسائط محلي", "ローカルメディアファイルを開く", "로컬 미디어 파일 열기", "開啟本機媒體檔案"],
        ["MediaFilterLabel"] = ["媒体文件", "Media files", "Mediendateien", "Fichiers multimédias", "Archivos multimedia", "ملفات الوسائط", "メディアファイル", "미디어 파일", "媒體檔案"],

        // —— 补全：主窗口标题与提示 ——
        ["CurrentVersion"] = ["当前版本", "Current version", "Aktuelle Version", "Version actuelle", "Versión actual", "الإصدار الحالي", "現在のバージョン", "현재 버전", "目前版本"],
        ["AddressTip"] = ["输入视频直链（支持 m3u8/mp4）或网页地址，回车播放；三击全选", "Enter a direct video link (m3u8/mp4) or web address, then press Enter; triple-click selects all", "Video-Direktlink (m3u8/mp4) oder Webadresse eingeben, Enter drücken; Dreiklick markiert alles", "Saisissez un lien vidéo direct (m3u8/mp4) ou une adresse web, puis Entrée ; triple-clic pour tout sélectionner", "Ingrese un enlace directo de vídeo (m3u8/mp4) o dirección web y pulse Enter; triple clic selecciona todo", "أدخل رابط فيديو مباشر (m3u8/mp4) أو عنوان ويب ثم اضغط Enter؛ ثلاث نقرات لتحديد الكل", "動画の直リンク（m3u8/mp4）または Web アドレスを入力して Enter、三回クリックで全選択", "동영상 직접 링크(m3u8/mp4) 또는 웹 주소를 입력하고 Enter, 세 번 클릭하면 전체 선택", "輸入影片直鏈（支援 m3u8/mp4）或網頁位址，Enter 播放；三擊全選"],

        // —— 补全：VM 附加文案 ——
        ["AutoShort"] = ["自动", "Auto", "Automatisch", "Automatique", "Automático", "تلقائي", "自動", "자동", "自動"],
        ["CastActionFailStop"] = ["投屏{0}连续失败：{1}", "Cast {0} failed repeatedly: {1}", "Übertragung {0} wiederholt fehlgeschlagen: {1}", "Diffusion {0} échouée à plusieurs reprises : {1}", "Transmisión {0} falló repetidamente: {1}", "فشل البث {0} بشكل متكرر: {1}", "キャスト{0}が連続失敗：{1}", "캐스트 {0} 반복 실패: {1}", "投屏{0}連續失敗：{1}"],
        ["AllFilesFilter"] = ["所有文件", "All files", "Alle Dateien", "Tous les fichiers", "Todos los archivos", "جميع الملفات", "すべてのファイル", "모든 파일", "所有檔案"],

        // —— 补全：中优先残留 ——
        ["EmptyDeviceHint"] = ["选择左侧设备后显示共享内容", "Select a device on the left to browse shares", "Links ein Gerät wählen, um Freigaben zu sehen", "Sélectionnez un appareil à gauche pour voir les partages", "Seleccione un dispositivo a la izquierda para ver recursos", "اختر جهازاً على اليسار لعرض المشاركة", "左のデバイスを選択すると共有内容が表示されます", "왼쪽에서 장치를 선택하면 공유 내용이 표시됩니다", "選擇左側裝置後顯示共享內容"],
        ["GpuAdapterIndex"] = ["显卡 {0}", "GPU {0}", "GPU {0}", "GPU {0}", "GPU {0}", "بطاقة الرسوميات {0}", "GPU {0}", "GPU {0}", "顯示卡 {0}"],
        ["UrlEnterHttp"] = ["请输入 http(s) 地址；本地文件请用「打开本地文件」。", "Enter an http(s) address; use Open Local File for local media.", "http(s)-Adresse eingeben; lokale Dateien über Lokale Datei öffnen.", "Saisissez une adresse http(s) ; utilisez Ouvrir un fichier local.", "Ingrese una dirección http(s); use Abrir archivo local para archivos locales.", "أدخل عنوان http(s)؛ للملفات المحلية استخدم فتح ملف محلي.", "http(s) アドレスを入力。ローカルファイルは「ローカルファイルを開く」を使用してください。", "http(s) 주소를 입력하세요. 로컬 파일은 로컬 파일 열기를 사용하세요.", "請輸入 http(s) 位址；本機檔案請用「開啟本機檔案」。"],
        ["NetworkVideo"] = ["网络视频", "Network video", "Netzwerkvideo", "Vidéo réseau", "Vídeo en red", "فيديو شبكي", "ネットワーク動画", "네트워크 동영상", "網路影片"],
        ["NetworkVideoSeparate"] = ["网络视频（分离音轨）", "Network video (separate audio)", "Netzwerkvideo (getrenntes Audio)", "Vidéo réseau (audio séparé)", "Vídeo en red (audio separado)", "فيديو شبكي (صوت منفصل)", "ネットワーク動画（音声分離）", "네트워크 동영상 (분리 오디오)", "網路影片（分離音軌）"],
        ["FetchPageFail"] = ["无法抓取页面：{0}", "Failed to fetch page: {0}", "Seite konnte nicht geladen werden: {0}", "Échec de récupération de la page : {0}", "Error al obtener la página: {0}", "فشل جلب الصفحة: {0}", "ページを取得できません：{0}", "페이지를 가져오지 못했습니다: {0}", "無法擷取頁面：{0}"],
        ["NoPlayableInPage"] = ["页面中未发现可播放的视频地址（支持 m3u8/mp4 直链；动态站点请确认 tools/yt-dlp.exe 存在）。", "No playable video address found (m3u8/mp4 direct links supported; dynamic sites need tools/yt-dlp.exe).", "Keine abspielbare Videoadresse gefunden (m3u8/mp4 direkt; dynamische Seiten benötigen tools/yt-dlp.exe).", "Aucune adresse vidéo lisible (liens m3u8/mp4 ; sites dynamiques nécessitent tools/yt-dlp.exe).", "No se encontró una dirección de vídeo reproducible (m3u8/mp4; sitios dinámicos requieren tools/yt-dlp.exe).", "لم يتم العثور على عنوان فيديو قابل للتشغيل (روابط m3u8/mp4؛ المواقع الديناميكية تحتاج tools/yt-dlp.exe).", "再生可能な動画アドレスがありません（m3u8/mp4 直リンク対応。動的サイトは tools/yt-dlp.exe が必要）。", "재생 가능한 동영상 주소가 없습니다 (m3u8/mp4 직접 링크 지원, 동적 사이트는 tools/yt-dlp.exe 필요).", "頁面中未發現可播放的影片位址（支援 m3u8/mp4 直鏈；動態網站請確認 tools/yt-dlp.exe 存在）。"],
        ["SourceAddressBar"] = ["地址栏", "Address bar", "Adressleiste", "Barre d'adresse", "Barra de direcciones", "شريط العنوان", "アドレスバー", "주소창", "網址列"],
        ["DeviceIsReceiver"] = ["{0} 是投屏接收端，无共享服务；可通过底部「投屏」推送媒体", "{0} is a cast receiver without shares; use Cast below to push media", "{0} ist ein Übertragungsempfänger ohne Freigaben; Medien unten über Übertragen senden", "{0} est un récepteur de diffusion sans partages ; utilisez Diffuser ci-dessous", "{0} es un receptor de transmisión sin recursos; use Transmitir abajo", "{0} مستقبل بث بلا مشاركة؛ استخدم البث في الأسفل", "{0} はキャスト受信側で共有サービスがありません。下部のキャストで送信できます", "{0}은 공유가 없는 캐스트 수신기입니다. 아래 캐스트로 미디어를 보내세요", "{0} 是投屏接收端，無共享服務；可透過底部「投屏」推送媒體"],
        ["DeviceNoService"] = ["{0} 未提供可用服务，无法选择", "{0} offers no usable service and cannot be selected", "{0} bietet keinen nutzbaren Dienst und ist nicht auswählbar", "{0} n'offre aucun service utilisable et ne peut être sélectionné", "{0} no ofrece servicios útiles y no se puede seleccionar", "{0} لا يوفر خدمة صالحة ولا يمكن اختياره", "{0} は利用可能なサービスがなく選択できません", "{0}은 사용 가능한 서비스가 없어 선택할 수 없습니다", "{0} 未提供可用服務，無法選擇"],
        ["LocalFileMeta"] = ["本地文件", "Local file", "Lokale Datei", "Fichier local", "Archivo local", "ملف محلي", "ローカルファイル", "로컬 파일", "本機檔案"],
        ["LocalSource"] = ["本地", "Local", "Lokal", "Local", "Local", "محلي", "ローカル", "로컬", "本機"],
        ["CastSwitchCleared"] = ["切换到新的投屏，已清空上一接收端", "Switched to a new cast target; previous receiver cleared", "Zu neuem Ziel gewechselt, vorheriger Empfänger geleert", "Bascule vers une nouvelle cible ; récepteur précédent vidé", "Cambiado a nuevo destino; receptor anterior vaciado", "تم التبديل إلى هدف بث جديد، ومسح المستقبل السابق", "新しいキャスト先に切り替え、前の受信側をクリアしました", "새 캐스트 대상으로 전환하고 이전 수신기를 지웠습니다", "切換到新的投屏，已清空上一接收端"],
        ["LocalShareFail"] = ["无法分享本地文件（文件路径无效或无可用局域网地址）", "Cannot share local file (invalid path or no usable LAN address)", "Lokale Datei kann nicht geteilt werden (ungültiger Pfad oder keine LAN-Adresse)", "Impossible de partager le fichier local (chemin invalide ou aucune adresse LAN)", "No se puede compartir el archivo local (ruta inválida o sin dirección LAN)", "لا يمكن مشاركة الملف المحلي (مسار غير صالح أو لا يوجد عنوان شبكة)", "ローカルファイルを共有できません（パスが無効または LAN アドレスがありません）", "로컬 파일을 공유할 수 없습니다 (잘못된 경로 또는 사용 가능한 LAN 주소 없음)", "無法分享本機檔案（檔案路徑無效或無可用區域網路位址）"],
        ["LocalSlice"] = ["本地切片", "Local slice", "Lokaler Ausschnitt", "Extrait local", "Segmento local", "مقطع محلي", "ローカルスライス", "로컬 조각", "本機切片"],
        ["LocalShare"] = ["本地分享", "Local share", "Lokale Freigabe", "Partage local", "Recurso local", "مشاركة محلية", "ローカル共有", "로컬 공유", "本機分享"],
        ["CastFromSlice"] = ["已从当前进度（{0}s）切片投屏到 {1}", "Casting from current position ({0}s) to {1}", "Ab aktueller Position ({0}s) an {1} übertragen", "Diffusion depuis la position actuelle ({0}s) vers {1}", "Transmitiendo desde la posición actual ({0}s) a {1}", "البث من الموضع الحالي ({0}ث) إلى {1}", "現在位置（{0}秒）から {1} へスライスキャストしました", "현재 위치({0}초)에서 {1}로 분할 캐스팅했습니다", "已從目前進度（{0}秒）切片投屏到 {1}"],
        ["CastToDevice"] = ["已投屏到 {0}", "Casting to {0}", "Übertragung an {0}", "Diffusion vers {0}", "Transmitiendo a {0}", "البث إلى {0}", "{0} へキャストしました", "{0}에 캐스팅했습니다", "已投屏到 {0}"],
        ["CastNote"] = ["（接收端自行播放；本机换片/停止不影响投屏，点「停止投屏」按钮结束）", "(Receiver plays independently; changing/stopping locally does not affect casting. Click Stop Casting to end.)", "(Empfänger spielt selbstständig; lokaler Wechsel/Stopp beeinflusst die Übertragung nicht. Mit Übertragung stoppen beenden.)", "(Le récepteur lit de façon autonome ; changer/arrêter localement n'affecte pas la diffusion. Cliquez sur Arrêter.)", "(El receptor reproduce por su cuenta; cambiar/detener localmente no afecta. Haga clic en Detener transmisión.)", "(المستقبل يشغل بشكل مستقل؛ التغيير/الإيقاف محلياً لا يؤثر على البث. انقر إيقاف البث للإنهاء.)", "（受信側は独立して再生。ローカルの変更/停止はキャストに影響しません。「キャストを停止」で終了）", "(수신기가 독립적으로 재생합니다. 로컬 변경/정지는 캐스팅에 영향 없습니다. 캐스팅 중지로 종료)", "（接收端自行播放；本機換片/停止不影響投屏，點「停止投屏」按鈕結束）"],
        ["LocalFileShared"] = [" · 本地文件已分享", " · local file shared", " · lokale Datei geteilt", " · fichier local partagé", " · archivo local compartido", " · تمت مشاركة الملف المحلي", " · ローカルファイルを共有しました", " · 로컬 파일이 공유되었습니다", " · 本機檔案已分享"],

        // —— 补全：15 色名（设置页下拉 / 色块 ToolTip） ——
        ["ColorFlame"] = ["火焰橙", "Flame Orange", "Flammenorange", "Orange flamme", "Naranja llama", "برتقالي لهبي", "フレームオレンジ", "플레임 오렌지", "火焰橙"],
        ["ColorChinaRed"] = ["中国红", "China Red", "China-Rot", "Rouge Chine", "Rojo China", "أحمر صيني", "チャイナレッド", "차이나 레드", "中國紅"],
        ["ColorCherry"] = ["樱桃粉", "Cherry Pink", "Kirschrosa", "Rose cerise", "Rosa cereza", "وردي كرزي", "チェリーピンク", "체리 핑크", "櫻桃粉"],
        ["ColorViolet"] = ["紫罗兰", "Violet", "Violett", "Violet", "Violeta", "بنفسجي", "バイオレット", "바이올렛", "紫羅蘭"],
        ["ColorIndigo"] = ["靛蓝", "Indigo", "Indigo", "Indigo", "Índigo", "نيلي", "インディゴ", "인디고", "靛藍"],
        ["ColorAzure"] = ["蔚蓝", "Azure", "Azur", "Azur", "Azul", "أزرق سماوي", "アジュール", "아주어", "蔚藍"],
        ["ColorSky"] = ["天青", "Sky Blue", "Himmelblau", "Bleu ciel", "Azul celeste", "سماوي", "スカイブルー", "스카이 블루", "天青"],
        ["ColorCyan"] = ["青碧", "Cyan", "Cyan", "Cyan", "Cian", "سياني", "シアン", "시안", "青碧"],
        ["ColorEmerald"] = ["翡翠绿", "Emerald", "Smaragdgrün", "Vert émeraude", "Verde esmeralda", "زمردي", "エメラルドグリーン", "에메랄드 그린", "翡翠綠"],
        ["ColorLime"] = ["青柠", "Lime", "Lime", "Vert citron", "Lima", "ليموني", "ライム", "라임", "青檸"],
        ["ColorAmber"] = ["琥珀黄", "Amber", "Bernstein", "Ambre", "Ámbar", "عنبري", "アンバー", "앰버", "琥珀黃"],
        ["ColorGoldOrange"] = ["金橙", "Golden Orange", "Goldorange", "Orange doré", "Naranja dorada", "برتقالي ذهبي", "ゴールドオレンジ", "골드 오렌지", "金橙"],
        ["ColorMint"] = ["薄荷", "Mint", "Minze", "Menthe", "Menta", "نعناعي", "ミント", "민트", "薄荷"],
        ["ColorRose"] = ["玫红", "Rose Red", "Rosarot", "Rouge rose", "Rojo rosa", "وردي", "ローズレッド", "로즈 레드", "玫紅"],
        ["ColorGraphite"] = ["石墨白", "Graphite White", "Graphitweiß", "Blanc graphite", "Blanco grafito", "أبيض غرافيت", "グラファイトホワイト", "그라파이트 화이트", "石墨白"],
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
