package com.openlightwars.ar.ui

import android.content.Context
import android.graphics.BitmapFactory
import android.opengl.GLES20
import android.opengl.GLSurfaceView
import android.opengl.GLUtils
import android.opengl.Matrix
import java.nio.ByteBuffer
import java.nio.ByteOrder
import java.nio.FloatBuffer
import java.nio.IntBuffer
import javax.microedition.khronos.egl.EGLConfig
import javax.microedition.khronos.opengles.GL10
import kotlin.math.cos
import kotlin.math.sin

/** Live state shared from Compose into the GL thread. */
class GlSceneState {
    @Volatile var weaponFile: String = "zz_m4.ofm"
    @Volatile var ads: Boolean = false
    @Volatile var recoil: Float = 0f
    @Volatile var yaw: Float = 0f
    @Volatile var pitch: Float = 0f
    @Volatile var accentR: Float = 0.06f
    @Volatile var accentG: Float = 0.72f
    @Volatile var accentB: Float = 0.51f
    // drones: x,y (screen-space offsets in radians), scale, boss flag
    @Volatile var drones: List<FloatArray> = emptyList()
}

private class Prim(
    val verts: FloatBuffer, val vertCount: Int,
    val indices: IntBuffer, val indexCount: Int,
    val texBytes: ByteArray?, val rgba: FloatArray,
) { var texId: Int = 0 }

private class GlModel(val prims: List<Prim>)

private fun loadModel(ctx: Context, name: String): GlModel? = try {
    val bytes = ctx.assets.open("models3d/$name").readBytes()
    val buf = ByteBuffer.wrap(bytes).order(ByteOrder.LITTLE_ENDIAN)
    val magic = ByteArray(4); buf.get(magic)
    if (String(magic) != "OFM1") null else {
        val primCount = buf.int
        val prims = ArrayList<Prim>()
        repeat(primCount) {
            val vc = buf.int; val ic = buf.int; val texLen = buf.int
            val rgba = FloatArray(4) { buf.float }
            val vBytes = ByteArray(vc * 8 * 4); buf.get(vBytes)
            val verts = ByteBuffer.wrap(vBytes).order(ByteOrder.LITTLE_ENDIAN).asFloatBuffer()
            val iBytes = ByteArray(ic * 4); buf.get(iBytes)
            val indices = ByteBuffer.wrap(iBytes).order(ByteOrder.LITTLE_ENDIAN).asIntBuffer()
            val tex = if (texLen > 0) ByteArray(texLen).also { buf.get(it) } else null
            prims.add(Prim(verts, vc, indices, ic, tex, rgba))
        }
        GlModel(prims)
    }
} catch (_: Exception) { null }

private const val VS = """
attribute vec3 aPos; attribute vec3 aNorm; attribute vec2 aUv;
uniform mat4 uMvp; uniform mat4 uModel;
varying vec3 vNorm; varying vec3 vWorld; varying vec2 vUv;
void main(){
  vec4 w = uModel * vec4(aPos,1.0);
  vWorld = w.xyz;
  vNorm = normalize(mat3(uModel) * aNorm);
  vUv = aUv;
  gl_Position = uMvp * vec4(aPos,1.0);
}
"""

private const val FS = """
precision mediump float;
varying vec3 vNorm; varying vec3 vWorld; varying vec2 vUv;
uniform sampler2D uTex; uniform vec4 uColor; uniform vec3 uAccent; uniform float uUseTex;
void main(){
  vec3 base = uUseTex > 0.5 ? texture2D(uTex, vUv).rgb : uColor.rgb;
  vec3 n = normalize(vNorm);
  vec3 lightDir = normalize(vec3(0.45, 0.85, 0.55));
  float diff = max(dot(n, lightDir), 0.0);
  vec3 viewDir = normalize(-vWorld);
  vec3 halfV = normalize(lightDir + viewDir);
  float spec = pow(max(dot(n, halfV), 0.0), 42.0) * 0.55;
  float rim = pow(1.0 - max(dot(n, viewDir), 0.0), 3.0);
  vec3 col = base * (0.38 + 0.85 * diff) + vec3(spec) + uAccent * rim * 0.55;
  // gentle distance shading so the model sits in the room, not on it
  float fog = clamp((-vWorld.z - 0.4) / 7.0, 0.0, 0.35);
  col = mix(col, vec3(0.55,0.60,0.68), fog);
  gl_FragColor = vec4(col, uColor.a);
}
"""

class Gl3dRenderer(private val ctx: Context, private val state: GlSceneState) : GLSurfaceView.Renderer {
    private var program = 0
    private var aPos = 0; private var aNorm = 0; private var aUv = 0
    private var uMvp = 0; private var uModel = 0; private var uTex = 0
    private var uColor = 0; private var uAccent = 0; private var uUseTex = 0
    private var width = 1; private var height = 1
    private val models = HashMap<String, GlModel?>()
    private var lastYaw = 0f; private var lastPitch = 0f
    private var swayX = 0f; private var swayY = 0f
    private var adsBlend = 0f
    private val startMs = System.currentTimeMillis()

    override fun onSurfaceCreated(gl: GL10?, config: EGLConfig?) {
        GLES20.glClearColor(0f, 0f, 0f, 0f)
        GLES20.glEnable(GLES20.GL_DEPTH_TEST)
        GLES20.glEnable(GLES20.GL_BLEND)
        GLES20.glBlendFunc(GLES20.GL_SRC_ALPHA, GLES20.GL_ONE_MINUS_SRC_ALPHA)
        program = buildProgram(VS, FS)
        aPos = GLES20.glGetAttribLocation(program, "aPos")
        aNorm = GLES20.glGetAttribLocation(program, "aNorm")
        aUv = GLES20.glGetAttribLocation(program, "aUv")
        uMvp = GLES20.glGetUniformLocation(program, "uMvp")
        uModel = GLES20.glGetUniformLocation(program, "uModel")
        uTex = GLES20.glGetUniformLocation(program, "uTex")
        uColor = GLES20.glGetUniformLocation(program, "uColor")
        uAccent = GLES20.glGetUniformLocation(program, "uAccent")
        uUseTex = GLES20.glGetUniformLocation(program, "uUseTex")
        models.clear()
    }

    override fun onSurfaceChanged(gl: GL10?, w: Int, h: Int) {
        width = w.coerceAtLeast(1); height = h.coerceAtLeast(1)
        GLES20.glViewport(0, 0, width, height)
    }

    private fun model(name: String): GlModel? {
        if (!models.containsKey(name)) {
            val m = loadModel(ctx, name)
            m?.prims?.forEach { p ->
                if (p.texBytes != null) {
                    val bmp = BitmapFactory.decodeByteArray(p.texBytes, 0, p.texBytes.size)
                    if (bmp != null) {
                        val ids = IntArray(1); GLES20.glGenTextures(1, ids, 0)
                        GLES20.glBindTexture(GLES20.GL_TEXTURE_2D, ids[0])
                        GLES20.glTexParameteri(GLES20.GL_TEXTURE_2D, GLES20.GL_TEXTURE_MIN_FILTER, GLES20.GL_LINEAR_MIPMAP_LINEAR)
                        GLES20.glTexParameteri(GLES20.GL_TEXTURE_2D, GLES20.GL_TEXTURE_MAG_FILTER, GLES20.GL_LINEAR)
                        GLES20.glTexParameteri(GLES20.GL_TEXTURE_2D, GLES20.GL_TEXTURE_WRAP_S, GLES20.GL_REPEAT)
                        GLES20.glTexParameteri(GLES20.GL_TEXTURE_2D, GLES20.GL_TEXTURE_WRAP_T, GLES20.GL_REPEAT)
                        GLUtils.texImage2D(GLES20.GL_TEXTURE_2D, 0, bmp, 0)
                        GLES20.glGenerateMipmap(GLES20.GL_TEXTURE_2D)
                        bmp.recycle()
                        p.texId = ids[0]
                    }
                }
            }
            models[name] = m
        }
        return models[name]
    }

    private fun drawModel(m: GlModel, modelMat: FloatArray, proj: FloatArray) {
        val mvp = FloatArray(16)
        Matrix.multiplyMM(mvp, 0, proj, 0, modelMat, 0)
        GLES20.glUniformMatrix4fv(uMvp, 1, false, mvp, 0)
        GLES20.glUniformMatrix4fv(uModel, 1, false, modelMat, 0)
        GLES20.glUniform3f(uAccent, state.accentR, state.accentG, state.accentB)
        for (p in m.prims) {
            p.verts.position(0)
            GLES20.glEnableVertexAttribArray(aPos)
            GLES20.glVertexAttribPointer(aPos, 3, GLES20.GL_FLOAT, false, 32, p.verts)
            p.verts.position(3)
            GLES20.glEnableVertexAttribArray(aNorm)
            GLES20.glVertexAttribPointer(aNorm, 3, GLES20.GL_FLOAT, false, 32, p.verts)
            p.verts.position(6)
            GLES20.glEnableVertexAttribArray(aUv)
            GLES20.glVertexAttribPointer(aUv, 2, GLES20.GL_FLOAT, false, 32, p.verts)
            if (p.texId != 0) {
                GLES20.glActiveTexture(GLES20.GL_TEXTURE0)
                GLES20.glBindTexture(GLES20.GL_TEXTURE_2D, p.texId)
                GLES20.glUniform1i(uTex, 0)
                GLES20.glUniform1f(uUseTex, 1f)
            } else GLES20.glUniform1f(uUseTex, 0f)
            GLES20.glUniform4f(uColor, p.rgba[0], p.rgba[1], p.rgba[2], p.rgba[3].coerceAtLeast(0.85f))
            p.indices.position(0)
            GLES20.glDrawElements(GLES20.GL_TRIANGLES, p.indexCount, GLES20.GL_UNSIGNED_INT, p.indices)
        }
        GLES20.glDisableVertexAttribArray(aPos)
        GLES20.glDisableVertexAttribArray(aNorm)
        GLES20.glDisableVertexAttribArray(aUv)
    }

    override fun onDrawFrame(gl: GL10?) {
        GLES20.glClear(GLES20.GL_COLOR_BUFFER_BIT or GLES20.GL_DEPTH_BUFFER_BIT)
        if (program == 0) return
        GLES20.glUseProgram(program)
        val t = (System.currentTimeMillis() - startMs) / 1000f
        val aspect = width.toFloat() / height
        adsBlend += ((if (state.ads) 1f else 0f) - adsBlend) * 0.18f
        val fov = 62f - adsBlend * 20f
        val proj = FloatArray(16)
        Matrix.perspectiveM(proj, 0, fov, aspect, 0.02f, 30f)

        // sway from look movement (lagging gun = held-in-hand feel)
        var dYaw = state.yaw - lastYaw; var dPitch = state.pitch - lastPitch
        if (dYaw > 3f) dYaw -= 6.283f; if (dYaw < -3f) dYaw += 6.283f
        lastYaw = state.yaw; lastPitch = state.pitch
        swayX = (swayX + dYaw * 0.55f) * 0.86f
        swayY = (swayY + dPitch * 0.55f) * 0.86f
        val bobX = sin(t * 1.7f) * 0.0035f * (1f - adsBlend)
        val bobY = cos(t * 2.3f) * 0.003f * (1f - adsBlend)
        val recoil = state.recoil

        // ---- drones (world objects, drawn first) ----
        model("drone.ofm")?.let { drone ->
            for (d in state.drones) {
                val m = FloatArray(16); Matrix.setIdentityM(m, 0)
                val dist = 3.2f
                val x = sin(d[0]) * dist
                val y = sin(d[1]) * dist + sin(t * 2.2f + d[3]) * 0.05f
                val z = -cos(d[0]) * dist
                Matrix.translateM(m, 0, x, y, z)
                Matrix.rotateM(m, 0, -d[0] * 57.3f, 0f, 1f, 0f)
                Matrix.rotateM(m, 0, sin(t * 1.4f + d[3]) * 7f, 0f, 0f, 1f)
                val s = d[2]
                Matrix.scaleM(m, 0, s, s, s)
                drawModel(drone, m, proj)
            }
        }

        // ---- first-person weapon viewmodel ----
        GLES20.glClear(GLES20.GL_DEPTH_BUFFER_BIT)
        model(state.weaponFile)?.let { gun ->
            val m = FloatArray(16); Matrix.setIdentityM(m, 0)
            // hip: lower-right, angled in; ADS: centred, sight line on crosshair
            val hipX = 0.17f; val hipY = -0.20f; val hipZ = -0.52f
            val adsX = 0f; val adsY = -0.115f; val adsZ = -0.42f
            val x = hipX + (adsX - hipX) * adsBlend + swayX.coerceIn(-0.05f, 0.05f) + bobX
            val y = hipY + (adsY - hipY) * adsBlend - swayY.coerceIn(-0.04f, 0.04f) + bobY + recoil * 0.018f
            val z = hipZ + (adsZ - hipZ) * adsBlend + recoil * 0.045f
            Matrix.translateM(m, 0, x, y, z)
            Matrix.rotateM(m, 0, (1f - adsBlend) * -7f + swayX * 55f, 0f, 1f, 0f)
            Matrix.rotateM(m, 0, recoil * 5.5f - swayY * 45f, 1f, 0f, 0f)
            Matrix.rotateM(m, 0, (1f - adsBlend) * 2.5f, 0f, 0f, 1f)
            val len = 0.62f
            Matrix.scaleM(m, 0, len, len, len)
            drawModel(gun, m, proj)
        }
    }

    private fun buildProgram(vs: String, fs: String): Int {
        fun shader(type: Int, src: String): Int {
            val id = GLES20.glCreateShader(type)
            GLES20.glShaderSource(id, src); GLES20.glCompileShader(id)
            return id
        }
        val p = GLES20.glCreateProgram()
        GLES20.glAttachShader(p, shader(GLES20.GL_VERTEX_SHADER, vs))
        GLES20.glAttachShader(p, shader(GLES20.GL_FRAGMENT_SHADER, fs))
        GLES20.glLinkProgram(p)
        return p
    }
}

fun createGl3dView(ctx: Context, state: GlSceneState): GLSurfaceView {
    return GLSurfaceView(ctx).apply {
        setEGLContextClientVersion(2)
        setEGLConfigChooser(8, 8, 8, 8, 16, 0)
        holder.setFormat(android.graphics.PixelFormat.TRANSLUCENT)
        setZOrderOnTop(true)
        setRenderer(Gl3dRenderer(ctx, state))
        renderMode = GLSurfaceView.RENDERMODE_CONTINUOUSLY
        isClickable = false; isFocusable = false
    }
}

val WEAPON_MODEL_FILES = mapOf(
    "pistol_spark" to "zz_glock.ofm", "pistol_viper" to "zz_pistol.ofm",
    "pistol_magnum" to "zz_revolver.ofm", "pistol_triad" to "zz_deagle.ofm",
    "pistol_ion" to "zz_pistol.ofm", "smg_kestrel" to "zz_mp5.ofm",
    "smg_vector" to "zz_smg.ofm", "smg_helix" to "zz_p90.ofm",
    "smg_mirage" to "zz_mp5.ofm", "rifle_caracal" to "zz_scar.ofm",
    "rifle_vanguard" to "zz_m4.ofm", "rifle_tempest" to "zz_ak.ofm",
    "rifle_phantom" to "zz_bren.ofm", "rifle_aurora" to "zz_vss.ofm",
    "rifle_scarab" to "zz_scar.ofm", "rifle_dmr_lynx" to "zz_dmr.ofm",
    "rifle_dmr_falcon" to "zz_hunting.ofm", "rifle_sniper_longbow" to "zz_sniper.ofm",
    "shotgun_breacher" to "zz_shotgun.ofm", "shotgun_striker" to "zz_aa12.ofm",
    "shotgun_slug" to "zz_spas.ofm", "heavy_mammoth" to "zz_lmg.ofm",
    "heavy_havoc" to "zz_rpg.ofm",
)
