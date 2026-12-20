package com.curplay

import android.content.Intent
import android.net.Uri
import android.os.Bundle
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
import androidx.compose.material.icons.filled.Radio
import androidx.compose.material.icons.filled.Settings
import androidx.compose.material.icons.filled.VideoLibrary
import androidx.compose.material3.Icon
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

private val Background = Color(0xFF0B1119)
private val Panel = Color(0xFF151F2B)
private val PanelLight = Color(0xFF1D2B3A)
private val Accent = Color(0xFF58B8FF)
private val Muted = Color(0xFF8FA2B5)
private val White = Color(0xFFF3F7FB)

class MainActivity : ComponentActivity() {
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        window.statusBarColor = android.graphics.Color.rgb(11, 17, 25)
        window.navigationBarColor = android.graphics.Color.rgb(11, 17, 25)
        setContent { CurPlayApp(::launchMaps, ::launchVk, ::launchBrowser) }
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
    onBrowser: () -> Unit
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
    var trackIndex by remember { mutableIntStateOf(1) }
    var isPlaying by remember { mutableStateOf(false) }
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
                    Row(Modifier.weight(1f).fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                        Column(Modifier.weight(1.25f).fillMaxHeight(), verticalArrangement = Arrangement.spacedBy(12.dp)) {
                            DashboardTile("НАВИГАЦИЯ", "Открыть карты", Icons.Default.Map, Modifier.weight(1f)) { onMaps() }
                            DashboardTile("ПОГОДА", "Прогноз появится после подключения источника", Icons.Default.Cloud, Modifier.weight(1f)) { selected = 6 }
                        }
                        Column(Modifier.weight(1f).fillMaxHeight(), verticalArrangement = Arrangement.spacedBy(12.dp)) {
                            MusicCard(
                                trackIndex = trackIndex,
                                playing = isPlaying,
                                onPrevious = { trackIndex = (trackIndex - 1).coerceAtLeast(1) },
                                onPlay = { isPlaying = !isPlaying },
                                onNext = { trackIndex++ },
                                modifier = Modifier.weight(1.25f)
                            )
                            Row(Modifier.weight(0.75f), horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                                MiniTile("РАДИО", Icons.Default.Radio, Modifier.weight(1f)) { selected = 3 }
                                MiniTile("VK ВИДЕО", Icons.Default.VideoLibrary, Modifier.weight(1f), onVk)
                            }
                        }
                    }
                    Spacer(Modifier.height(10.dp))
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
    trackIndex: Int, playing: Boolean, onPrevious: () -> Unit, onPlay: () -> Unit,
    onNext: () -> Unit, modifier: Modifier
) {
    Column(modifier.clip(RoundedCornerShape(20.dp)).background(Panel).padding(16.dp),
        verticalArrangement = Arrangement.SpaceBetween) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Icon(Icons.Default.MusicNote, null, tint = Accent, modifier = Modifier.size(24.dp))
            Spacer(Modifier.width(8.dp))
            Text("МУЗЫКА", color = Muted, fontSize = 10.sp, letterSpacing = 1.2.sp, fontWeight = FontWeight.Bold)
        }
        Row(verticalAlignment = Alignment.CenterVertically) {
            Box(Modifier.size(76.dp).clip(RoundedCornerShape(14.dp)).background(PanelLight),
                contentAlignment = Alignment.Center) {
                Icon(Icons.Default.MusicNote, null, tint = Accent, modifier = Modifier.size(35.dp))
            }
            Spacer(Modifier.width(12.dp))
            Column {
                Text("CurPlay Player", color = White, fontWeight = FontWeight.SemiBold, fontSize = 15.sp)
                Text("Трек #$trackIndex • Источник не выбран", color = Muted, fontSize = 10.sp)
            }
        }
        Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.Center, verticalAlignment = Alignment.CenterVertically) {
            Surface(onClick = onPrevious, color = PanelLight, shape = CircleShape) {
                Icon(Icons.Default.NavigateBefore, "Предыдущий трек", tint = White, modifier = Modifier.padding(8.dp).size(24.dp))
            }
            Spacer(Modifier.width(16.dp))
            Surface(onClick = onPlay, color = Accent, shape = CircleShape) {
                Icon(Icons.Default.PlayArrow, if (playing) "Пауза" else "Воспроизвести",
                    tint = Background, modifier = Modifier.padding(10.dp).size(28.dp))
            }
            Spacer(Modifier.width(16.dp))
            Surface(onClick = onNext, color = PanelLight, shape = CircleShape) {
                Icon(Icons.Default.NavigateNext, "Следующий трек", tint = White, modifier = Modifier.padding(8.dp).size(24.dp))
            }
        }
    }
}
