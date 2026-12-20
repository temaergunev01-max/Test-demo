package com.curplay

import android.content.Intent
import android.net.Uri
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.provider.Settings
import org.json.JSONArray
import java.net.HttpURLConnection
import java.net.URL
import java.net.URLEncoder
import java.util.concurrent.Executors
import android.content.ComponentName
import android.media.MediaMetadata
import android.media.session.MediaController as AndroidMediaController
import android.media.session.MediaSessionManager
import android.media.session.PlaybackState
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Cloud
import androidx.compose.material.icons.filled.Home
import androidx.compose.material.icons.filled.Language
import androidx.compose.material.icons.filled.Map
import androidx.compose.material.icons.filled.MusicNote
import androidx.compose.material.icons.filled.NavigateBefore
import androidx.compose.material.icons.filled.NavigateNext
import androidx.compose.material.icons.filled.PlayArrow
import androidx.compose.material.icons.filled.Pause
import androidx.compose.material.icons.filled.Radio
import androidx.compose.material.icons.filled.Settings
import androidx.compose.material.icons.filled.VideoLibrary
import androidx.compose.material3.Icon
import androidx.compose.material3.Button
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import java.time.LocalTime
import java.time.format.DateTimeFormatter
import androidx.media3.common.MediaItem
import androidx.media3.common.Player
import androidx.media3.session.MediaController as Media3Controller
import androidx.media3.session.SessionToken
import com.google.common.util.concurrent.ListenableFuture

private val Background = Color(0xFF0B1119)
private val Panel = Color(0xFF151F2B)
private val PanelLight = Color(0xFF1D2B3A)
private val Accent = Color(0xFF58B8FF)
private val Muted = Color(0xFF8FA2B5)
private val White = Color(0xFFF3F7FB)

private data class RadioStation(val name: String, val country: String, val streamUrl: String)

class MainActivity : ComponentActivity() {

    private val mainHandler = Handler(Looper.getMainLooper())
    private var radioPlayer: Media3Controller? = null
    private var radioControllerFuture: ListenableFuture<Media3Controller>? = null
    private var radioStatus by mutableStateOf("Вставьте ссылку на интернет-поток")
    private var radioIsPlaying by mutableStateOf(false)
    private var radioStations by mutableStateOf<List<RadioStation>>(emptyList())
    private var radioLoading by mutableStateOf(false)
    private var radioSearch by mutableStateOf("")
    private var currentRadioStation by mutableStateOf("Радио не выбрано")
    private val radioExecutor = Executors.newSingleThreadExecutor()

    private fun searchRadioStations(query: String = radioSearch) {
        radioSearch = query
        radioLoading = true
        radioExecutor.execute {
            var connection: HttpURLConnection? = null
            try {
                val encoded = URLEncoder.encode(query.trim(), "UTF-8")
                val url = if (query.isBlank()) {
                    "https://de1.api.radio-browser.info/json/stations/search?limit=30&order=clickcount&reverse=true&hidebroken=true&language=Russian"
                } else {
                    "https://de1.api.radio-browser.info/json/stations/search?limit=30&order=clickcount&reverse=true&hidebroken=true&name=$encoded"
                }
                connection = (URL(url).openConnection() as HttpURLConnection).apply {
                    requestMethod = "GET"
                    connectTimeout = 10000
                    readTimeout = 10000
                    setRequestProperty("User-Agent", "CurPlay/0.1 Android")
                    setRequestProperty("Accept", "application/json")
                }
                val body = connection.inputStream.bufferedReader().use { it.readText() }
                val json = JSONArray(body)
                val found = buildList {
                    for (i in 0 until json.length()) {
                        val item = json.optJSONObject(i) ?: continue
                        val name = item.optString("name").trim()
                        val stream = item.optString("url_resolved").trim().ifBlank { item.optString("url").trim() }
                        if (name.isNotBlank() && stream.startsWith("http")) {
                            add(RadioStation(name, item.optString("country", ""), stream))
                        }
                    }
                }.distinctBy { it.streamUrl }
                mainHandler.post {
                    radioStations = found
                    radioLoading = false
                    if (found.isEmpty()) radioStatus = "Станции не найдены. Попробуйте другой запрос."
                }
            } catch (_: Exception) {
                mainHandler.post {
                    radioLoading = false
                    radioStatus = "Не удалось загрузить каталог. Проверьте интернет и повторите поиск."
                }
            } finally {
                connection?.disconnect()
            }
        }
    }

    private fun playRadio(url: String, stationName: String = "Моя станция") {
        val uri = Uri.parse(url.trim())
        if (uri.scheme !in listOf("http", "https") || uri.host.isNullOrBlank()) {
            radioStatus = "Укажите корректную ссылку http:// или https://"
            return
        }
        currentRadioStation = stationName
        val player = radioPlayer
        if (player == null) {
            radioStatus = "Радиосервис запускается. Повторите выбор станции через секунду."
            return
        }
        runCatching {
            radioStatus = "Подключение к потоку…"
            player.setMediaItem(MediaItem.fromUri(uri))
            player.prepare()
            player.play()
        }.onFailure { radioStatus = "Не удалось запустить радиопоток" }
    }

    private fun stopRadio() {
        radioPlayer?.pause()
        radioIsPlaying = false
        radioStatus = "Воспроизведение остановлено"
    }

    private fun connectRadioService() {
        val token = SessionToken(this, ComponentName(this, RadioPlaybackService::class.java))
        val future = Media3Controller.Builder(this, token).buildAsync()
        radioControllerFuture = future
        future.addListener({
            runCatching {
                val controller = future.get()
                radioPlayer = controller
                controller.addListener(object : Player.Listener {
                    override fun onIsPlayingChanged(isPlaying: Boolean) {
                        radioIsPlaying = isPlaying
                        if (isPlaying) radioStatus = "Эфир воспроизводится"
                    }
                    override fun onPlaybackStateChanged(state: Int) {
                        if (state == Player.STATE_BUFFERING) radioStatus = "Подключение к потоку…"
                    }
                    override fun onPlayerError(error: androidx.media3.common.PlaybackException) {
                        radioIsPlaying = false
                        radioStatus = "Не удалось открыть поток. Проверьте ссылку и подключение."
                    }
                })
                radioIsPlaying = controller.isPlaying
            }.onFailure {
                radioStatus = "Не удалось подключить фоновый радиосервис"
            }
        }, { command -> mainHandler.post(command) })
    }
    private val mediaManager by lazy { getSystemService(MEDIA_SESSION_SERVICE) as MediaSessionManager }
    private var activeController: AndroidMediaController? = null
    private var sessionsListenerRegistered = false
    private var mediaTitle by mutableStateOf("Медиаплеер не подключён")
    private var mediaArtist by mutableStateOf("Разрешите доступ к медиасеансам")
    private var mediaPlaying by mutableStateOf(false)
    private var hasMediaSession by mutableStateOf(false)
    private val controllerCallback = object : AndroidMediaController.Callback() {
        override fun onMetadataChanged(metadata: MediaMetadata?) { updateMetadata(metadata) }
        override fun onPlaybackStateChanged(state: PlaybackState?) { mediaPlaying = state?.state == PlaybackState.STATE_PLAYING }
        override fun onSessionDestroyed() {
            activeController = null
            hasMediaSession = false
            mediaTitle = "Нет активного воспроизведения"
            mediaArtist = "Запустите музыку в приложении"
        }
    }
    private val sessionsListener = MediaSessionManager.OnActiveSessionsChangedListener { controllers ->
        mainHandler.post { selectMediaSession(controllers.orEmpty()) }
    }
    private fun hasMediaAccess(): Boolean =
        Settings.Secure.getString(contentResolver, "enabled_notification_listeners")?.contains(packageName) == true

    private fun refreshMediaSessions() {
        if (!hasMediaAccess()) {
            hasMediaSession = false
            mediaTitle = "Медиаплеер не подключён"
            mediaArtist = "Нажмите, чтобы выдать разрешение"
            return
        }
        try {
            selectMediaSession(mediaManager.getActiveSessions(ComponentName(this, CurPlayNotificationListener::class.java)))
        } catch (_: SecurityException) { hasMediaSession = false }
    }
    private fun selectMediaSession(controllers: List<AndroidMediaController>) {
        val next = controllers.firstOrNull { it.playbackState?.state == PlaybackState.STATE_PLAYING }
            ?: controllers.firstOrNull()
        if (activeController?.sessionToken != next?.sessionToken) {
            activeController?.unregisterCallback(controllerCallback)
            activeController = next
            activeController?.registerCallback(controllerCallback, mainHandler)
        }
        hasMediaSession = next != null
        updateMetadata(next?.metadata)
        mediaPlaying = next?.playbackState?.state == PlaybackState.STATE_PLAYING
        if (next == null) {
            mediaTitle = "Нет активного воспроизведения"
            mediaArtist = "Запустите музыку в приложении"
        }
    }
    private fun updateMetadata(metadata: MediaMetadata?) {
        mediaTitle = metadata?.getString(MediaMetadata.METADATA_KEY_TITLE)?.takeIf { it.isNotBlank() } ?: "Неизвестный трек"
        mediaArtist = metadata?.getString(MediaMetadata.METADATA_KEY_ARTIST)?.takeIf { it.isNotBlank() } ?: "Неизвестный исполнитель"
    }
    private fun requestMediaAccess() {
        runCatching { startActivity(Intent(Settings.ACTION_NOTIFICATION_LISTENER_SETTINGS)) }
    }
    private fun mediaPrevious() { runCatching { activeController?.transportControls?.skipToPrevious() } }
    private fun mediaNext() { runCatching { activeController?.transportControls?.skipToNext() } }
    private fun mediaTogglePlayback() {
        runCatching {
            val controls = activeController?.transportControls ?: return
            if (mediaPlaying) controls.pause() else controls.play()
        }
    }
    override fun onStart() {
        super.onStart()
        if (hasMediaAccess() && !sessionsListenerRegistered) {
            runCatching {
                mediaManager.addOnActiveSessionsChangedListener(
                    sessionsListener, ComponentName(this, CurPlayNotificationListener::class.java), mainHandler
                )
                sessionsListenerRegistered = true
            }
        }
        refreshMediaSessions()
    }
    override fun onStop() {
        if (sessionsListenerRegistered) {
            runCatching { mediaManager.removeOnActiveSessionsChangedListener(sessionsListener) }
            sessionsListenerRegistered = false
        }
        activeController?.unregisterCallback(controllerCallback)
        activeController = null
        super.onStop()
    }
    override fun onDestroy() {
        radioControllerFuture?.let { Media3Controller.releaseFuture(it) }
        radioPlayer = null
        radioExecutor.shutdownNow()
        super.onDestroy()
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        window.statusBarColor = android.graphics.Color.rgb(11, 17, 25)
        window.navigationBarColor = android.graphics.Color.rgb(11, 17, 25)
        connectRadioService()
        searchRadioStations("")
        setContent { CurPlayApp(::launchMaps, ::launchVk, ::launchBrowser, mediaTitle, mediaArtist, mediaPlaying, hasMediaSession, ::mediaPrevious, ::mediaTogglePlayback, ::mediaNext, ::requestMediaAccess, radioStatus, radioIsPlaying, radioStations, radioLoading, radioSearch, currentRadioStation, ::searchRadioStations, ::playRadio, ::stopRadio) }
    }

    private fun launchMaps() {
        val intent = Intent(Intent.ACTION_VIEW, Uri.parse("geo:0,0?q=navigation"))
        runCatching { startActivity(intent) }
    }

    private fun launchVk() {
        val intent = packageManager.getLaunchIntentForPackage("com.vkontakte.android")
            ?: Intent(Intent.ACTION_VIEW, Uri.parse("https://vk.com"))
        runCatching { startActivity(intent) }
    }

    private fun launchBrowser() {
        val intent = Intent(Intent.ACTION_VIEW, Uri.parse("https://www.google.com"))
        runCatching { startActivity(intent) }
    }
}

private data class NavItem(val title: String, val icon: ImageVector)

@Composable
private fun CurPlayApp(
    onMaps: () -> Unit,
    onVk: () -> Unit,
    onBrowser: () -> Unit,
    mediaTitle: String, mediaArtist: String, mediaPlaying: Boolean, hasMediaSession: Boolean,
    onPrevious: () -> Unit, onTogglePlayback: () -> Unit, onNext: () -> Unit, onConnectMedia: () -> Unit,
    radioStatus: String, radioIsPlaying: Boolean, radioStations: List<RadioStation>, radioLoading: Boolean,
    radioSearch: String, currentRadioStation: String, onSearchRadio: (String) -> Unit,
    onPlayRadio: (String, String) -> Unit, onStopRadio: () -> Unit
) {
    val items = listOf(
        NavItem("Главная", Icons.Default.Home),
        NavItem("Карты", Icons.Default.Map),
        NavItem("Музыка", Icons.Default.MusicNote),
        NavItem("Радио", Icons.Default.Radio),
        NavItem("VK Видео", Icons.Default.VideoLibrary),
        NavItem("Браузер", Icons.Default.Language),
        NavItem("Погода", Icons.Default.Cloud),
        NavItem("Настройки", Icons.Default.Settings)
    )
    var selected by remember { mutableIntStateOf(0) }
    val time = remember { LocalTime.now().format(DateTimeFormatter.ofPattern("HH:mm")) }

    MaterialTheme {
        Surface(modifier = Modifier.fillMaxSize(), color = Background) {
            Row(Modifier.fillMaxSize().padding(14.dp)) {
                Column(
                    Modifier.width(178.dp).fillMaxHeight()
                        .clip(RoundedCornerShape(22.dp)).background(Panel).padding(12.dp),
                    verticalArrangement = Arrangement.SpaceBetween
                ) {
                    Column {
                        Text("CURPLAY", color = White, fontSize = 23.sp, fontWeight = FontWeight.Black)
                        Text("TRUCK MULTIMEDIA", color = Muted, fontSize = 9.sp, letterSpacing = 1.4.sp)
                        Spacer(Modifier.height(24.dp))
                        items.forEachIndexed { index, item ->
                            val active = selected == index
                            Row(
                                Modifier.fillMaxWidth().padding(vertical = 3.dp)
                                    .clip(RoundedCornerShape(13.dp))
                                    .background(if (active) PanelLight else Color.Transparent)
                                    .clickable {
                                        selected = index
                                        when (index) {
                                            1 -> onMaps()
                                            4 -> onVk()
                                            5 -> onBrowser()
                                        }
                                    }.padding(horizontal = 11.dp, vertical = 12.dp),
                                verticalAlignment = Alignment.CenterVertically
                            ) {
                                Icon(item.icon, null, tint = if (active) Accent else Muted, modifier = Modifier.size(19.dp))
                                Spacer(Modifier.width(10.dp))
                                Text(item.title, color = if (active) White else Muted, fontSize = 13.sp,
                                    fontWeight = if (active) FontWeight.SemiBold else FontWeight.Normal)
                            }
                        }
                    }
                    Text("CURPLAY  •  0.1.0", color = Muted, fontSize = 10.sp)
                }

                Spacer(Modifier.width(14.dp))
                Column(Modifier.weight(1f).fillMaxHeight()) {
                    Row(
                        Modifier.fillMaxWidth().padding(horizontal = 4.dp, vertical = 5.dp),
                        horizontalArrangement = Arrangement.SpaceBetween,
                        verticalAlignment = Alignment.CenterVertically
                    ) {
                        Column {
                            Text(if (selected == 0) "Добро пожаловать" else items[selected].title,
                                color = White, fontSize = 24.sp, fontWeight = FontWeight.Bold)
                            Text("Ваша мультимедийная система", color = Muted, fontSize = 12.sp)
                        }
                        Row(verticalAlignment = Alignment.CenterVertically) {
                            Box(Modifier.size(8.dp).clip(CircleShape).background(Color(0xFF45D39A)))
                            Spacer(Modifier.width(7.dp))
                            Text("ONLINE", color = Muted, fontSize = 11.sp, fontWeight = FontWeight.Bold)
                            Spacer(Modifier.width(20.dp))
                            Text(time, color = White, fontSize = 25.sp, fontWeight = FontWeight.Bold)
                        }
                    }

                    Spacer(Modifier.height(14.dp))
                    if (selected == 3) {
                        RadioPanel(radioStatus, radioIsPlaying, radioStations, radioLoading, radioSearch, currentRadioStation, onSearchRadio, onPlayRadio, onStopRadio, Modifier.weight(1f).fillMaxWidth())
                    } else {
                    Row(Modifier.weight(1f).fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                        Column(Modifier.weight(1.25f).fillMaxHeight(), verticalArrangement = Arrangement.spacedBy(12.dp)) {
                            DashboardTile("НАВИГАЦИЯ", "Открыть карты", Icons.Default.Map, Modifier.weight(1f)) { onMaps() }
                            DashboardTile("ПОГОДА", "Прогноз появится после подключения источника", Icons.Default.Cloud, Modifier.weight(1f)) { selected = 6 }
                        }
                        Column(Modifier.weight(1f).fillMaxHeight(), verticalArrangement = Arrangement.spacedBy(12.dp)) {
                            MusicCard(
                                title = mediaTitle, artist = mediaArtist, playing = mediaPlaying,
                                connected = hasMediaSession, onPrevious = onPrevious, onPlay = onTogglePlayback,
                                onNext = onNext, onConnect = onConnectMedia, modifier = Modifier.weight(1.25f)
                            )
                            Row(Modifier.weight(0.75f), horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                                MiniTile("РАДИО", Icons.Default.Radio, Modifier.weight(1f)) { selected = 3 }
                                MiniTile("VK ВИДЕО", Icons.Default.VideoLibrary, Modifier.weight(1f), onVk)
                            }
                        }
                    }
                    Spacer(Modifier.height(10.dp))
                    }
                    Text("Сенсорное управление • Мышь • Подготовка к кнопкам руля", color = Muted, fontSize = 10.sp,
                        modifier = Modifier.padding(start = 4.dp))
                }
            }
        }
    }
}

@Composable
private fun DashboardTile(
    eyebrow: String, title: String, icon: ImageVector, modifier: Modifier, onClick: () -> Unit
) {
    Column(
        modifier.clip(RoundedCornerShape(20.dp)).background(Panel)
            .clickable(onClick = onClick).padding(18.dp),
        verticalArrangement = Arrangement.SpaceBetween
    ) {
        Icon(icon, null, tint = Accent, modifier = Modifier.size(30.dp))
        Column {
            Text(eyebrow, color = Muted, fontSize = 10.sp, letterSpacing = 1.2.sp, fontWeight = FontWeight.Bold)
            Spacer(Modifier.height(5.dp))
            Text(title, color = White, fontSize = 17.sp, fontWeight = FontWeight.SemiBold)
        }
    }
}

@Composable
private fun MiniTile(title: String, icon: ImageVector, modifier: Modifier, onClick: () -> Unit) {
    Column(
        modifier.clip(RoundedCornerShape(18.dp)).background(Panel)
            .clickable(onClick = onClick).padding(14.dp),
        verticalArrangement = Arrangement.SpaceBetween
    ) {
        Icon(icon, null, tint = Accent, modifier = Modifier.size(25.dp))
        Text(title, color = White, fontSize = 12.sp, fontWeight = FontWeight.Bold)
    }
}


@Composable
private fun MusicCard(
    title: String, artist: String, playing: Boolean, connected: Boolean,
    onPrevious: () -> Unit, onPlay: () -> Unit, onNext: () -> Unit,
    onConnect: () -> Unit, modifier: Modifier
) {
    Column(modifier.clip(RoundedCornerShape(20.dp)).background(Panel).padding(16.dp),
        verticalArrangement = Arrangement.SpaceBetween) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Icon(Icons.Default.MusicNote, null, tint = Accent, modifier = Modifier.size(24.dp))
            Spacer(Modifier.width(8.dp))
            Text("МУЗЫКА", color = Muted, fontSize = 10.sp, letterSpacing = 1.2.sp, fontWeight = FontWeight.Bold)
            Spacer(Modifier.weight(1f))
            Text(if (connected) "MEDIA" else "НЕ ПОДКЛЮЧЕНО",
                color = if (connected) Color(0xFF45D39A) else Muted, fontSize = 9.sp, fontWeight = FontWeight.Bold)
        }
        Row(verticalAlignment = Alignment.CenterVertically) {
            Box(Modifier.size(76.dp).clip(RoundedCornerShape(14.dp)).background(PanelLight), contentAlignment = Alignment.Center) {
                Icon(Icons.Default.MusicNote, null, tint = Accent, modifier = Modifier.size(35.dp))
            }
            Spacer(Modifier.width(12.dp))
            Column(Modifier.weight(1f)) {
                Text(title, color = White, fontWeight = FontWeight.SemiBold, fontSize = 14.sp, maxLines = 2)
                Spacer(Modifier.height(4.dp))
                Text(artist, color = Muted, fontSize = 10.sp, maxLines = 1)
            }
        }
        Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.Center, verticalAlignment = Alignment.CenterVertically) {
            Surface(onClick = onPrevious, color = PanelLight, shape = CircleShape) {
                Icon(Icons.Default.NavigateBefore, "Предыдущий трек", tint = White, modifier = Modifier.padding(8.dp).size(24.dp))
            }
            Spacer(Modifier.width(16.dp))
            Surface(onClick = onPlay, color = Accent, shape = CircleShape) {
                Icon(if (playing) Icons.Default.Pause else Icons.Default.PlayArrow,
                    if (playing) "Пауза" else "Воспроизвести", tint = Background, modifier = Modifier.padding(10.dp).size(28.dp))
            }
            Spacer(Modifier.width(16.dp))
            Surface(onClick = onNext, color = PanelLight, shape = CircleShape) {
                Icon(Icons.Default.NavigateNext, "Следующий трек", tint = White, modifier = Modifier.padding(8.dp).size(24.dp))
            }
        }
        if (!connected) {
            Text("Подключить управление медиаплеером", color = Accent, fontSize = 11.sp,
                modifier = Modifier.fillMaxWidth().clickable(onClick = onConnect).padding(top = 2.dp))
        }
    }
}

@Composable
private fun RadioPanel(
    status: String, isPlaying: Boolean, stations: List<RadioStation>, loading: Boolean,
    search: String, currentStation: String, onSearch: (String) -> Unit,
    onPlay: (String, String) -> Unit, onStop: () -> Unit, modifier: Modifier
) {
    var directUrl by remember { mutableStateOf("") }
    var searchText by remember { mutableStateOf(search) }
    Column(modifier.clip(RoundedCornerShape(22.dp)).background(Panel).padding(18.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Icon(Icons.Default.Radio, null, tint = Accent, modifier = Modifier.size(30.dp))
            Spacer(Modifier.width(10.dp))
            Column(Modifier.weight(1f)) {
                Text("ИНТЕРНЕТ-РАДИО", color = White, fontSize = 18.sp, fontWeight = FontWeight.Bold)
                Text(currentStation, color = Muted, fontSize = 11.sp, maxLines = 1)
            }
            Button(onClick = onStop, enabled = isPlaying) {
                Icon(Icons.Default.Pause, null)
                Spacer(Modifier.width(5.dp))
                Text("Стоп")
            }
        }
        Text(status, color = if (isPlaying) Color(0xFF45D39A) else Muted, fontSize = 12.sp)
        Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            OutlinedTextField(value = searchText, onValueChange = { searchText = it }, modifier = Modifier.weight(1f),
                label = { Text("Поиск радиостанции") }, singleLine = true)
            Button(onClick = { onSearch(searchText) }, enabled = !loading) { Text("Найти") }
        }
        if (loading) Text("Загружаем станции…", color = Accent, fontSize = 12.sp)
        LazyColumn(modifier = Modifier.weight(1f).fillMaxWidth(), verticalArrangement = Arrangement.spacedBy(6.dp)) {
            items(stations) { station ->
                Row(
                    Modifier.fillMaxWidth().clip(RoundedCornerShape(12.dp)).background(PanelLight)
                        .clickable { onPlay(station.streamUrl, station.name) }.padding(horizontal = 12.dp, vertical = 10.dp),
                    verticalAlignment = Alignment.CenterVertically
                ) {
                    Icon(Icons.Default.Radio, null, tint = Accent, modifier = Modifier.size(22.dp))
                    Spacer(Modifier.width(10.dp))
                    Column(Modifier.weight(1f)) {
                        Text(station.name, color = White, fontSize = 13.sp, fontWeight = FontWeight.SemiBold, maxLines = 1)
                        Text(station.country.ifBlank { "Интернет-станция" }, color = Muted, fontSize = 10.sp, maxLines = 1)
                    }
                    Icon(Icons.Default.PlayArrow, "Слушать ${'$'}{station.name}", tint = Accent)
                }
            }
        }
        Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            OutlinedTextField(value = directUrl, onValueChange = { directUrl = it }, modifier = Modifier.weight(1f),
                label = { Text("Своя ссылка на поток") }, singleLine = true)
            Button(onClick = { onPlay(directUrl, "Моя станция") }, enabled = directUrl.isNotBlank()) { Text("Открыть") }
        }
        Text("Каталог предоставляется Radio Browser. Доступность потоков зависит от самих радиостанций.", color = Muted, fontSize = 10.sp)
    }
}