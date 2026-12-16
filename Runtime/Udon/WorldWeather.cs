// The weather of a world: rain level, storm, fog, lightning with thunder. It sets the shader globals the package's
// shaders read (WeatherState.cginc, RainState.cginc), so the sky, the towers, the traffic, the rain and the wet
// surfaces change together, each with the fade the shaders give it. Everything is local: each player has their own
// weather. No Update: delayed events only.
//
// Other behaviours set it with _SetRain, _SetStorm, _SetFog and _SetTraffic. Behaviours that follow it are listed as
// listeners: they get the event _OnWeather when the rain or the storm changes, _OnTraffic when the traffic's density
// changes and _OnThunder when thunder is due, and read Rain, Storm, Fog, TrafficDensity, ThunderNear and
// ThunderStrength from here. With listenersPlayThunder the thunder is theirs to play; otherwise, and when there is
// no listener, it plays here.
//
// The flash cannot trigger seizures by its rhythm: it is ONE peak that only decays, and no flash starts within one
// second of the start of the one before, whatever asked for it. The thunder of a strike whose flash was left out
// still plays.
using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

namespace OTTLabs.WorldTools.Udon
{
    [UdonBehaviourSyncMode(BehaviourSyncMode.None)]
    public class WorldWeather : UdonSharpBehaviour
    {
        [Header("Start state")]
        [SerializeField, Range(0, 3), Tooltip("0 off, 1 light, 2 heavy, 3 storm rain")] private int rain = 2;
        [SerializeField, Tooltip("Lightning and thunder, and the storm's wind in the rain")] private bool storm = true;
        [SerializeField] private bool fog = true;
        [SerializeField, Tooltip("The traffic's density; 0.7 is the density the traffic shaders are made for")] private float trafficDensity = 0.7f;

        [Header("Rain streaks")]
        [SerializeField] private MeshRenderer rainRenderer;
        [SerializeField, Tooltip("A second layer of streaks, half a phase on, for the storm rain")] private MeshRenderer rainStormLayer;
        [SerializeField, Tooltip("The streaks' colour; its alpha is not used")] private Color rainColor = new Color(0.493f, 0.536f, 0.629f, 1f);
        [SerializeField, Tooltip("The streaks' alpha in light, heavy and storm rain")] private Vector3 rainAlpha = new Vector3(0.14f, 0.32f, 0.42f);
        [SerializeField, Tooltip("How much stronger the streaks are while the storm is on (not in storm rain)")] private float stormAlphaGain = 1.25f;
        [SerializeField, Tooltip("The rain's drift in calm weather, in the storm and in storm rain: the winds the rain's stop maps are baked for")] private Vector3 wind = new Vector3(0.35f, 1.8f, 5f);
        [SerializeField, Tooltip("The rain's speed of fall in calm weather, in the storm and in storm rain")] private Vector3 fallSpeed = new Vector3(10f, 13f, 16f);

        [Header("Fog sheets (off with the fog)")]
        [SerializeField] private GameObject[] fogSheets;

        [Header("Lightning")]
        [SerializeField] private Light lightningLight;
        [SerializeField] private float lightningLightIntensity = 1.4f;
        [SerializeField] private float lightningLightPitch = 30f;
        [SerializeField] private float stormMinInterval = 9f;
        [SerializeField] private float stormMaxInterval = 26f;
        [SerializeField] private float galeMinInterval = 2.5f;
        [SerializeField] private float galeMaxInterval = 8f;

        [Header("Thunder (played here unless the listeners play it)")]
        [SerializeField] private AudioSource thunderSource;
        [SerializeField] private AudioClip[] thunderNear;
        [SerializeField] private AudioClip[] thunderFar;
        [SerializeField, Range(0f, 1f)] private float thunderVolume = 0.5f;
        [SerializeField, Tooltip("Below this height the thunder is quieter")] private float undergroundBelowY = -100000f;
        [SerializeField, Range(0f, 1f)] private float undergroundThunder = 0.25f;

        [Header("Listeners")]
        [SerializeField, Tooltip("Behaviours that get _OnWeather, _OnTraffic and _OnThunder")] private UdonSharpBehaviour[] listeners;
        [SerializeField, Tooltip("The listeners play the thunder; this behaviour plays none")] private bool listenersPlayThunder;

        [Header("Quality globals")]
        [SerializeField, Tooltip("Set _UdonDepthOff and _UdonQuality at the start. Off when something else sets them.")] private bool setQualityGlobals = true;
        [SerializeField, Tooltip("1: no shader reads the camera's depth texture")] private float depthOff = 1f;
        [SerializeField] private float quality;

        private const float WeatherFade = 12f;          // WEATHER_FADE of WeatherState.cginc
        private const float FlashMinGap = 1.0f;         // seconds between two flash onsets, at least
        private const float FlashStepSeconds = 0.06f;
        private const float AuthoredDensity = 0.7f;     // the traffic density the shaders take for 1

        private int _idWFrom, _idWTo, _idW2From, _idW2To, _idWAt, _idWClock, _idFlash, _idAzimuth;
        private int _idRainOff, _idRainFrom, _idRainAt, _idDepthOff, _idQuality;
        private int _idColor, _idWindX, _idSpeed, _idPhase;
        private MaterialPropertyBlock _rainBlock;
        private float[] _flashCurve;

        private Vector4 _wFrom, _wTo, _w2From, _w2To;
        private float _wAt, _wClock;
        private bool _wSet;
        private Vector4 _rainFrom;
        private float _rainAt;
        private float _rainOffSet = -1f;
        private bool _stormChainActive;
        private bool _galeWasOn;
        private int _flashStep = -1;
        private float _flashPeak;
        private float _lastOnset = -100f;
        private bool _thunderNearPending;
        private float _thunderPendingVolume;
        private int _lastNear = -1, _lastNear2 = -1, _lastFar = -1, _lastFar2 = -1;
        private bool _ready;

        public int Rain => rain;
        public bool Storm => storm;
        public bool Fog => fog;
        public float TrafficDensity => trafficDensity;
        /// <summary>The thunder that is due is a near strike's.</summary>
        public bool ThunderNear => _thunderNearPending;
        /// <summary>How strong the thunder that is due is: 1 for a near strike, 0.7 to 1 for a far one.</summary>
        public float ThunderStrength => _thunderPendingVolume;

        void Start()
        {
            _idWFrom = VRCShader.PropertyToID("_UdonWeatherFrom");
            _idWTo = VRCShader.PropertyToID("_UdonWeatherTo");
            _idW2From = VRCShader.PropertyToID("_UdonWeather2From");
            _idW2To = VRCShader.PropertyToID("_UdonWeather2To");
            _idWAt = VRCShader.PropertyToID("_UdonWeatherAt");
            _idWClock = VRCShader.PropertyToID("_UdonWeatherClock");
            _idFlash = VRCShader.PropertyToID("_UdonLightningFlash");
            _idAzimuth = VRCShader.PropertyToID("_UdonLightningAzimuth");
            _idRainOff = VRCShader.PropertyToID("_UdonRainOff");
            _idRainFrom = VRCShader.PropertyToID("_UdonRainFrom");
            _idRainAt = VRCShader.PropertyToID("_UdonRainAt");
            _idDepthOff = VRCShader.PropertyToID("_UdonDepthOff");
            _idQuality = VRCShader.PropertyToID("_UdonQuality");
            _idColor = VRCShader.PropertyToID("_Color");
            _idWindX = VRCShader.PropertyToID("_WindX");
            _idSpeed = VRCShader.PropertyToID("_Speed");
            _idPhase = VRCShader.PropertyToID("_PhaseShift");
            _rainBlock = new MaterialPropertyBlock();
            _flashCurve = new float[] { 1.0f, 0.85f, 0.6f, 0.35f, 0.15f, 0.05f, 0f };
            if (setQualityGlobals)
            {
                VRCShader.SetGlobalFloat(_idDepthOff, depthOff);
                VRCShader.SetGlobalFloat(_idQuality, quality);
            }
            _ready = true;
            _SetFlash(0f);
            _ApplyFog();
            _ApplyStorm();          // applies the rain too
        }

        // ---- what other behaviours set; none of these is network callable
        public void _SetRain(int level)
        {
            rain = Mathf.Clamp(level, 0, 3);
            if (_ready) _ApplyRain();
        }

        public void _SetStorm(bool on)
        {
            storm = on;
            if (_ready) _ApplyStorm();
        }

        public void _SetFog(bool on)
        {
            fog = on;
            if (_ready) _ApplyFog();
        }

        public void _SetTraffic(float density)
        {
            trafficDensity = Mathf.Clamp01(density);
            _Tell("_OnTraffic");
            if (_ready) _WeatherGlobals();
        }

        // the listeners get an event; the answer is how many there were
        private int _Tell(string eventName)
        {
            if (listeners == null) return 0;
            int told = 0;
            for (int i = 0; i < listeners.Length; i++)
                if (listeners[i] != null)
                {
                    listeners[i].SendCustomEvent(eventName);
                    told++;
                }
            return told;
        }

        // ---- rain
        private float _RainOffAt(float from, float now, float wet, float dry)
        {
            float dur = _rainOffSet < from ? wet : dry;         // a lower off-ness = wetter
            return Mathf.Lerp(from, _rainOffSet, Mathf.Clamp01((now - _rainAt) / dur));
        }

        private void _RainGlobals(float off, bool snap)
        {
            float now = Time.timeSinceLevelLoad;
            if (snap) _rainFrom = new Vector4(off, off, off, 0f);
            else _rainFrom = new Vector4(_RainOffAt(_rainFrom.x, now, 2f, 4f), _RainOffAt(_rainFrom.y, now, 8f, 25f),
                                         _RainOffAt(_rainFrom.z, now, 20f, 90f), 0f);
            _rainAt = now;
            _rainOffSet = off;
            VRCShader.SetGlobalVector(_idRainFrom, _rainFrom);
            VRCShader.SetGlobalFloat(_idRainAt, now);
            VRCShader.SetGlobalFloat(_idRainOff, off);
        }

        private void _ApplyRain()
        {
            float off = rain == 0 ? 1f : (rain == 1 ? 0.5f : 0f);
            if (_rainOffSet < 0f || off != _rainOffSet) _RainGlobals(off, _rainOffSet < 0f);
            bool gale = rain == 3;
            if (rainRenderer != null)
            {
                rainRenderer.gameObject.SetActive(rain > 0);
                if (rain > 0)
                {
                    float a = rain == 1 ? rainAlpha.x : (gale ? rainAlpha.z : rainAlpha.y);
                    if (storm && !gale) a *= stormAlphaGain;
                    _rainBlock.SetColor(_idColor, new Color(rainColor.r, rainColor.g, rainColor.b, a));
                    _rainBlock.SetFloat(_idWindX, gale ? wind.z : (storm ? wind.y : wind.x));
                    _rainBlock.SetFloat(_idSpeed, gale ? fallSpeed.z : (storm ? fallSpeed.y : fallSpeed.x));
                    _rainBlock.SetFloat(_idPhase, 0f);
                    rainRenderer.SetPropertyBlock(_rainBlock);
                    if (rainStormLayer != null)
                    {
                        rainStormLayer.gameObject.SetActive(gale);
                        if (gale)
                        {
                            _rainBlock.SetFloat(_idPhase, 0.5f);
                            rainStormLayer.SetPropertyBlock(_rainBlock);
                        }
                    }
                }
            }
            if (gale && storm && !_galeWasOn) SendCustomEventDelayedSeconds(nameof(_GaleKick), Random.Range(1f, 2.5f));
            _galeWasOn = gale;
            _Tell("_OnWeather");
            _WeatherGlobals();
        }

        // ---- the weather state the sky, the towers and the traffic read (WeatherState.cginc)
        private float _WindClockAt(float now)
        {
            float w0 = _wFrom.y, w1 = _wTo.y;
            float u = Mathf.Clamp(now - _wAt, 0f, WeatherFade);
            return _wClock + w0 * u + (w1 - w0) * u * u / (2f * WeatherFade) + w1 * Mathf.Max(now - _wAt - WeatherFade, 0f);
        }

        private void _WeatherGlobals()
        {
            float now = Time.timeSinceLevelLoad;                // the shaders' _Time.y
            float rainAmt = rain == 0 ? 0f : (rain == 1 ? 0.45f : (rain == 2 ? 1f : 1.45f));
            float windAmt = rain == 3 ? 2.2f : (storm ? 1f : 0.6f);
            float lightning = storm ? (rain == 3 ? 2.5f : 1f) : 0f;
            Vector4 to = new Vector4(rainAmt, windAmt, lightning, 1f);
            Vector4 to2 = new Vector4(trafficDensity / AuthoredDensity, fog ? 1f : 0.5f, 0f, 0f);
            if (!_wSet)
            {
                _wFrom = to;
                _w2From = to2;
                _wClock = now;
                _wSet = true;
            }
            else
            {
                float k = Mathf.Clamp01((now - _wAt) / WeatherFade);
                _wClock = _WindClockAt(now);
                _wFrom = Vector4.Lerp(_wFrom, _wTo, k);
                _w2From = Vector4.Lerp(_w2From, _w2To, k);
            }
            _wTo = to;
            _w2To = to2;
            _wAt = now;
            VRCShader.SetGlobalVector(_idWFrom, _wFrom);
            VRCShader.SetGlobalVector(_idWTo, _wTo);
            VRCShader.SetGlobalVector(_idW2From, _w2From);
            VRCShader.SetGlobalVector(_idW2To, _w2To);
            VRCShader.SetGlobalFloat(_idWAt, _wAt);
            VRCShader.SetGlobalFloat(_idWClock, _wClock);
        }

        private void _ApplyFog()
        {
            if (fogSheets != null)
                for (int i = 0; i < fogSheets.Length; i++)
                    if (fogSheets[i] != null) fogSheets[i].SetActive(fog);
            _WeatherGlobals();
        }

        // ---- storm: strikes at random intervals while it is on
        private void _ApplyStorm()
        {
            _ApplyRain();
            if (storm)
            {
                if (!_stormChainActive)
                {
                    _stormChainActive = true;
                    SendCustomEventDelayedSeconds(nameof(_StormTick), Random.Range(2f, 6f));
                }
            }
            else
            {
                _flashStep = -1;
                _SetFlash(0f);
            }
        }

        public void _StormTick()
        {
            if (!storm) { _stormChainActive = false; return; }
            _Strike();
            bool gale = rain == 3;
            SendCustomEventDelayedSeconds(nameof(_StormTick), gale ? Random.Range(galeMinInterval, galeMaxInterval)
                                                                   : Random.Range(stormMinInterval, stormMaxInterval));
        }

        public void _GaleKick()
        {
            if (storm && rain == 3) _Strike();
        }

        // a flash may start only when the last one started a second or more ago
        private bool _OnsetAllowed()
        {
            return Time.timeSinceLevelLoad - _lastOnset >= FlashMinGap;
        }

        private void _FlashStart()
        {
            _lastOnset = Time.timeSinceLevelLoad;
            bool running = _flashStep >= 0;
            _flashStep = 0;
            if (!running) _FlashStep();
        }

        private void _Strike()
        {
            bool gale = rain == 3;
            bool near = Random.value < (gale ? 0.45f : 0.3f);
            if (_OnsetAllowed())
            {
                _flashPeak = near ? Random.Range(0.8f, 1f) : Random.Range(0.35f, 0.7f);
                float azimuth = Random.Range(0f, 6.2831853f);
                VRCShader.SetGlobalFloat(_idAzimuth, azimuth);
                if (lightningLight != null)
                    lightningLight.transform.rotation = Quaternion.Euler(lightningLightPitch, azimuth * Mathf.Rad2Deg + 180f, 0f);
                _FlashStart();
                if (gale && Random.value < 0.4f) SendCustomEventDelayedSeconds(nameof(_Restroke), Random.Range(1.1f, 1.6f));
            }
            _thunderNearPending = near;
            _thunderPendingVolume = near ? 1f : Random.Range(0.7f, 1f);
            SendCustomEventDelayedSeconds(nameof(_Thunder), near ? Random.Range(0.3f, 1.0f) : Random.Range(1.6f, 4.5f));
        }

        public void _Restroke()
        {
            if (!storm || !_OnsetAllowed()) return;
            _flashPeak = Mathf.Max(_flashPeak * Random.Range(0.6f, 0.9f), 0.3f);
            _FlashStart();
        }

        public void _FlashStep()
        {
            if (_flashStep < 0) return;
            if (_flashStep >= _flashCurve.Length)
            {
                _flashStep = -1;
                _SetFlash(0f);
                return;
            }
            _SetFlash(_flashCurve[_flashStep] * _flashPeak);
            _flashStep++;
            SendCustomEventDelayedSeconds(nameof(_FlashStep), FlashStepSeconds);
        }

        private void _SetFlash(float f)
        {
            VRCShader.SetGlobalFloat(_idFlash, f);
            if (lightningLight != null)
            {
                lightningLight.intensity = f * lightningLightIntensity;
                lightningLight.enabled = f > 0.01f;
            }
        }

        // ---- thunder: a take that is not one of the last two, quieter underground
        private int _Pick(int count, int last, int last2)
        {
            if (count <= 0) return -1;
            int k = Random.Range(0, count);
            for (int tries = 0; tries < 8 && count > 2 && (k == last || k == last2); tries++) k = Random.Range(0, count);
            return k;
        }

        public void _Thunder()
        {
            if (!storm) return;
            // with no listener to play it, the thunder plays here
            if (listenersPlayThunder && _Tell("_OnThunder") > 0) return;
            if (thunderSource == null) return;
            bool near = _thunderNearPending && thunderNear != null && thunderNear.Length > 0;
            AudioClip clip = null;
            if (near)
            {
                int k = _Pick(thunderNear.Length, _lastNear, _lastNear2);
                _lastNear2 = _lastNear;
                _lastNear = k;
                clip = thunderNear[k];
            }
            else if (thunderFar != null && thunderFar.Length > 0)
            {
                int k = _Pick(thunderFar.Length, _lastFar, _lastFar2);
                _lastFar2 = _lastFar;
                _lastFar = k;
                clip = thunderFar[k];
            }
            if (clip == null) return;
            float v = _thunderPendingVolume * thunderVolume;
            VRCPlayerApi me = Networking.LocalPlayer;
            if (Utilities.IsValid(me) && me.GetPosition().y < undergroundBelowY) v *= undergroundThunder;
            thunderSource.PlayOneShot(clip, Mathf.Clamp01(v));
        }
    }
}
