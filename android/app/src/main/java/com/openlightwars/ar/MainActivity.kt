package com.openlightwars.ar

import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.darkColorScheme
import androidx.compose.ui.graphics.Color
import com.openlightwars.ar.ui.OpenLightWarsApp

class MainActivity : ComponentActivity() {
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        setContent {
            MaterialTheme(
                colorScheme = darkColorScheme(
                    primary = Color(0xFF10E07A),
                    onPrimary = Color(0xFF04150B),
                    secondary = Color(0xFF22D3EE),
                    background = Color(0xFF050B1A),
                    surface = Color(0xFF0B1730),
                    onBackground = Color(0xFFF8FAFC),
                    onSurface = Color(0xFFF8FAFC),
                ),
            ) {
                OpenLightWarsApp()
            }
        }
    }
}
