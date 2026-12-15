package app.tvbeam.sender.ui

import androidx.compose.animation.AnimatedContent
import androidx.compose.animation.core.RepeatMode
import androidx.compose.animation.core.animateFloat
import androidx.compose.animation.core.infiniteRepeatable
import androidx.compose.animation.core.rememberInfiniteTransition
import androidx.compose.animation.core.tween
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.togetherWith
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.text.BasicText
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.TextAutoSize
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material3.Button
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.ElevatedCard
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.FilledTonalButton
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.LocalContentColor
import androidx.compose.material3.LocalTextStyle
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Scaffold
import androidx.compose.material3.SegmentedButton
import androidx.compose.material3.SegmentedButtonDefaults
import androidx.compose.material3.SingleChoiceSegmentedButtonRow
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import app.tvbeam.sender.AudioOutput
import app.tvbeam.sender.CastStatus
import app.tvbeam.sender.CastTarget
import app.tvbeam.sender.Quality
import app.tvbeam.sender.R
import app.tvbeam.sender.showThirdPartyNotices

@Composable
fun MainScreen(
    status: CastStatus,
    devices: List<CastTarget>,
    quality: Quality,
    audio: AudioOutput,
    manualHost: String,
    showAddTile: Boolean,
    onQualityChange: (Quality) -> Unit,
    onAudioChange: (AudioOutput) -> Unit,
    onManualHostChange: (String) -> Unit,
    onConnectManual: () -> Unit,
    onScanQr: () -> Unit,
    onCast: (CastTarget) -> Unit,
    onStop: () -> Unit,
    onDismissError: () -> Unit,
    onAddTile: () -> Unit,
) {
    val busy = status is CastStatus.Live || status is CastStatus.Connecting
    Scaffold { insets ->
        LazyColumn(
            contentPadding = PaddingValues(
                start = 20.dp,
                end = 20.dp,
                top = insets.calculateTopPadding() + 24.dp,
                bottom = insets.calculateBottomPadding() + 32.dp,
            ),
            verticalArrangement = Arrangement.spacedBy(12.dp),
        ) {
            item { Header() }
            item {
                AnimatedContent(
                    targetState = status,
                    contentKey = { it::class },
                    transitionSpec = { fadeIn() togetherWith fadeOut() },
                    label = "status",
                ) { StatusCard(it, onStop, onDismissError) }
            }

            item { SectionTitle(stringResource(R.string.section_tvs)) }
            if (devices.isEmpty()) {
                item { SearchingCard() }
            } else {
                items(devices, key = { "${it.host}:${it.port}" }) { device ->
                    DeviceCard(device, enabled = !busy) { onCast(device) }
                }
            }
            item { ManualConnectCard(manualHost, enabled = !busy, onManualHostChange, onConnectManual, onScanQr) }

            item { SectionTitle(stringResource(R.string.section_settings)) }
            item { SettingsCard(quality, audio, enabled = !busy, showAddTile, onQualityChange, onAudioChange, onAddTile) }
            item {
                Text(
                    stringResource(R.string.drm_hint),
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                    modifier = Modifier.padding(horizontal = 4.dp, vertical = 8.dp),
                )
            }
            item {
                val context = LocalContext.current
                TextButton(onClick = { showThirdPartyNotices(context) }) { Text(stringResource(R.string.open_source_licenses)) }
            }
        }
    }
}

@Composable
private fun Header() {
    Column(Modifier.padding(horizontal = 4.dp, vertical = 8.dp)) {
        Text(stringResource(R.string.app_name), style = MaterialTheme.typography.displaySmall, fontWeight = FontWeight.SemiBold)
        Text(
            stringResource(R.string.tagline),
            style = MaterialTheme.typography.bodyLarge,
            color = MaterialTheme.colorScheme.onSurfaceVariant,
        )
    }
}

@Composable
private fun SectionTitle(text: String) {
    Text(
        text,
        style = MaterialTheme.typography.titleSmall,
        color = MaterialTheme.colorScheme.primary,
        modifier = Modifier.padding(start = 4.dp, top = 12.dp),
    )
}

@Composable
private fun StatusCard(status: CastStatus, onStop: () -> Unit, onDismissError: () -> Unit) {
    when (status) {
        CastStatus.Idle -> Spacer(Modifier.size(0.dp))
        is CastStatus.Connecting -> Card(
            colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.secondaryContainer),
        ) {
            Row(Modifier.fillMaxWidth().padding(20.dp), verticalAlignment = Alignment.CenterVertically) {
                CircularProgressIndicator(Modifier.size(24.dp), strokeWidth = 3.dp)
                Spacer(Modifier.width(16.dp))
                Text(stringResource(R.string.connecting_to, status.target), style = MaterialTheme.typography.titleMedium)
            }
        }
        is CastStatus.Live -> Card(
            colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.primaryContainer),
        ) {
            Column(Modifier.fillMaxWidth().padding(20.dp)) {
                Row(verticalAlignment = Alignment.CenterVertically) {
                    LiveDot()
                    Spacer(Modifier.width(10.dp))
                    Text(stringResource(R.string.live), style = MaterialTheme.typography.labelLarge, fontWeight = FontWeight.Bold)
                }
                Spacer(Modifier.size(8.dp))
                Text(status.target, style = MaterialTheme.typography.headlineSmall, fontWeight = FontWeight.SemiBold)
                Text(
                    stringResource(R.string.live_details, status.width, status.height),
                    style = MaterialTheme.typography.bodyMedium,
                    color = MaterialTheme.colorScheme.onPrimaryContainer.copy(alpha = 0.75f),
                )
                Spacer(Modifier.size(16.dp))
                Button(onClick = onStop, modifier = Modifier.fillMaxWidth()) { Text(stringResource(R.string.stop_streaming)) }
            }
        }
        is CastStatus.Failed -> Card(
            colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.errorContainer),
        ) {
            Column(Modifier.fillMaxWidth().padding(start = 20.dp, end = 8.dp, top = 16.dp, bottom = 4.dp)) {
                Text(
                    status.message,
                    style = MaterialTheme.typography.bodyLarge,
                    color = MaterialTheme.colorScheme.onErrorContainer,
                    modifier = Modifier.padding(end = 12.dp),
                )
                TextButton(onClick = onDismissError, modifier = Modifier.align(Alignment.End)) { Text(stringResource(R.string.ok)) }
            }
        }
    }
}

@Composable
private fun LiveDot() {
    val pulse by rememberInfiniteTransition(label = "pulse").animateFloat(
        initialValue = 1f,
        targetValue = 0.3f,
        animationSpec = infiniteRepeatable(tween(900), RepeatMode.Reverse),
        label = "alpha",
    )
    Box(Modifier.size(10.dp).alpha(pulse).background(Color(0xFFE53935), CircleShape))
}

@Composable
private fun SearchingCard() {
    Card(colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.surfaceContainerHigh)) {
        Column(Modifier.fillMaxWidth().padding(20.dp)) {
            Text(stringResource(R.string.searching), style = MaterialTheme.typography.titleMedium)
            Spacer(Modifier.size(12.dp))
            LinearProgressIndicator(Modifier.fillMaxWidth())
            Spacer(Modifier.size(12.dp))
            Text(
                stringResource(R.string.searching_hint),
                style = MaterialTheme.typography.bodyMedium,
                color = MaterialTheme.colorScheme.onSurfaceVariant,
            )
        }
    }
}

@Composable
private fun DeviceCard(device: CastTarget, enabled: Boolean, onClick: () -> Unit) {
    ElevatedCard(onClick = onClick, enabled = enabled) {
        Row(Modifier.fillMaxWidth().padding(16.dp), verticalAlignment = Alignment.CenterVertically) {
            Surface(shape = CircleShape, color = MaterialTheme.colorScheme.secondaryContainer) {
                Icon(
                    painterResource(R.drawable.ic_tv),
                    contentDescription = null,
                    modifier = Modifier.padding(12.dp).size(24.dp),
                    tint = MaterialTheme.colorScheme.onSecondaryContainer,
                )
            }
            Spacer(Modifier.width(16.dp))
            Column(Modifier.weight(1f)) {
                Text(device.name, style = MaterialTheme.typography.titleMedium)
                Text(
                    device.host,
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
            }
            Icon(
                painterResource(R.drawable.ic_cast),
                contentDescription = stringResource(R.string.cast),
                tint = MaterialTheme.colorScheme.primary,
            )
        }
    }
}

@Composable
private fun ManualConnectCard(
    host: String,
    enabled: Boolean,
    onChange: (String) -> Unit,
    onConnect: () -> Unit,
    onScanQr: () -> Unit,
) {
    Card(colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.surfaceContainer)) {
        Column(Modifier.fillMaxWidth().padding(16.dp)) {
            Text(stringResource(R.string.manual_title), style = MaterialTheme.typography.titleSmall)
            Spacer(Modifier.size(4.dp))
            Text(
                stringResource(R.string.manual_hint),
                style = MaterialTheme.typography.bodySmall,
                color = MaterialTheme.colorScheme.onSurfaceVariant,
            )
            Spacer(Modifier.size(12.dp))
            Row(verticalAlignment = Alignment.CenterVertically) {
                OutlinedTextField(
                    value = host,
                    onValueChange = onChange,
                    modifier = Modifier.weight(1f),
                    singleLine = true,
                    enabled = enabled,
                    placeholder = { Text("192.168.0.42") },
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Uri, imeAction = ImeAction.Go),
                    keyboardActions = KeyboardActions(onGo = { onConnect() }),
                )
                Spacer(Modifier.width(12.dp))
                FilledTonalButton(onClick = onConnect, enabled = enabled && host.isNotBlank()) { Text(stringResource(R.string.manual_go)) }
            }
            Spacer(Modifier.size(12.dp))
            OutlinedButton(onClick = onScanQr, enabled = enabled, modifier = Modifier.fillMaxWidth()) {
                Icon(painterResource(R.drawable.ic_qr_scan), contentDescription = null, modifier = Modifier.size(18.dp))
                Spacer(Modifier.width(8.dp))
                Text(stringResource(R.string.scan_qr))
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun SettingsCard(
    quality: Quality,
    audio: AudioOutput,
    enabled: Boolean,
    showAddTile: Boolean,
    onQualityChange: (Quality) -> Unit,
    onAudioChange: (AudioOutput) -> Unit,
    onAddTile: () -> Unit,
) {
    Card(colors = CardDefaults.cardColors(containerColor = MaterialTheme.colorScheme.surfaceContainer)) {
        Column(Modifier.fillMaxWidth().padding(16.dp)) {
            Text(stringResource(R.string.quality), style = MaterialTheme.typography.titleSmall)
            Spacer(Modifier.size(12.dp))
            SingleChoiceSegmentedButtonRow(Modifier.fillMaxWidth()) {
                Quality.entries.forEachIndexed { index, q ->
                    SegmentedButton(
                        selected = q == quality,
                        onClick = { onQualityChange(q) },
                        enabled = enabled,
                        shape = SegmentedButtonDefaults.itemShape(index, Quality.entries.size),
                        // No check mark: the fill already shows the selection, and the icon would
                        // squeeze long labels ("Ausgewogen", "Gebalanceerd") out of the segment.
                        icon = {},
                    ) { SegmentLabel(stringResource(q.label)) }
                }
            }
            Spacer(Modifier.size(8.dp))
            Text(
                stringResource(quality.description),
                style = MaterialTheme.typography.bodySmall,
                color = MaterialTheme.colorScheme.onSurfaceVariant,
            )
            HorizontalDivider(Modifier.padding(vertical = 16.dp))
            Text(stringResource(R.string.audio_title), style = MaterialTheme.typography.titleSmall)
            Spacer(Modifier.size(12.dp))
            SingleChoiceSegmentedButtonRow(Modifier.fillMaxWidth()) {
                AudioOutput.entries.forEachIndexed { index, output ->
                    SegmentedButton(
                        selected = output == audio,
                        onClick = { onAudioChange(output) },
                        enabled = enabled,
                        shape = SegmentedButtonDefaults.itemShape(index, AudioOutput.entries.size),
                        icon = {},
                    ) { SegmentLabel(stringResource(output.label)) }
                }
            }
            Spacer(Modifier.size(8.dp))
            Text(
                stringResource(audio.description),
                style = MaterialTheme.typography.bodySmall,
                color = MaterialTheme.colorScheme.onSurfaceVariant,
            )
            if (showAddTile) {
                HorizontalDivider(Modifier.padding(vertical = 16.dp))
                Row(verticalAlignment = Alignment.CenterVertically) {
                    Column(Modifier.weight(1f)) {
                        Text(stringResource(R.string.tile_title), style = MaterialTheme.typography.titleSmall)
                        Text(
                            stringResource(R.string.tile_desc),
                            style = MaterialTheme.typography.bodySmall,
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                        )
                    }
                    Spacer(Modifier.width(12.dp))
                    FilledTonalButton(onClick = onAddTile) { Text(stringResource(R.string.tile_add)) }
                }
            }
        }
    }
}

/** Single-line label that shrinks instead of wrapping when a translation is long. */
@Composable
private fun SegmentLabel(text: String) {
    val style = LocalTextStyle.current
    BasicText(
        text = text,
        style = style.copy(color = LocalContentColor.current),
        maxLines = 1,
        autoSize = TextAutoSize.StepBased(minFontSize = 10.sp, maxFontSize = style.fontSize, stepSize = 0.5.sp),
    )
}
