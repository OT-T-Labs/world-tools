using UnityEngine;

namespace OTTLabs.Editor.World
{
    /// <summary>
    /// What the weather driver of one world is given: where it sits, how the world starts, the rain's streaks, the fog's
    /// sheets, the lightning's light, the thunder, and who follows it. One asset a world, anywhere under Assets.
    /// </summary>
    [CreateAssetMenu(menuName = "OTT Labs/World Tools/Weather Settings", fileName = "World Weather", order = 2007)]
    public sealed class WorldWeatherSettings : ScriptableObject
    {
        [Header("The driver")]
        [Tooltip("Hierarchy path of the object that carries the driver (OTTLabs.WorldTools.Udon.WorldWeather). It is made when it is missing.")]
        public string driverPath = "Weather/Weather Driver";

        [Header("How the world starts")]
        [Range(0, 3), Tooltip("0 off, 1 light, 2 heavy, 3 storm rain")]
        public int rain = 2;

        [Tooltip("Lightning and thunder, and the storm's wind in the rain")]
        public bool storm = true;

        public bool fog = true;

        [Tooltip("The traffic's density; 0.7 is the density the traffic shaders are made for")]
        public float trafficDensity = 0.7f;

        [Header("Rain streaks")]
        [Tooltip("The rain settings: the first of their renderers is the streaks, the second the storm rain's second layer; their material's winds and speeds are the driver's. Empty: the only rain settings asset in the project.")]
        public WorldRainSettings rainSettings;

        [Tooltip("The streaks' colour; its alpha is not used")]
        public Color rainColor = new Color(0.493f, 0.536f, 0.629f, 1f);

        [Tooltip("The streaks' alpha in light, heavy and storm rain")]
        public Vector3 rainAlpha = new Vector3(0.14f, 0.32f, 0.42f);

        [Tooltip("How much stronger the streaks are while the storm is on")]
        public float stormAlphaGain = 1.25f;

        [Header("Fog")]
        [Tooltip("Hierarchy paths of the fog's sheets: they are off while the fog is off")]
        public string[] fogSheets = new string[0];

        [Header("Lightning")]
        [Tooltip("Hierarchy path of the light a flash lights the world with. Empty: none.")]
        public string lightningLight = "";

        public float lightningLightIntensity = 1.4f;

        [Tooltip("Degrees the flash's light looks down")]
        public float lightningLightPitch = 30f;

        [Tooltip("Seconds between two strikes in the storm: the least and the most")]
        public Vector2 stormInterval = new Vector2(9f, 26f);

        [Tooltip("Seconds between two strikes in storm rain: the least and the most")]
        public Vector2 galeInterval = new Vector2(2.5f, 8f);

        [Header("Thunder")]
        [Tooltip("Hierarchy path of the audio source the driver plays thunder through. Empty: none.")]
        public string thunderSource = "";

        public AudioClip[] thunderNear = new AudioClip[0];

        public AudioClip[] thunderFar = new AudioClip[0];

        [Range(0f, 1f)]
        public float thunderVolume = 0.5f;

        [Tooltip("Below this world height the thunder is quieter")]
        public float undergroundBelowY = -100000f;

        [Range(0f, 1f)]
        public float undergroundThunder = 0.25f;

        [Header("Listeners")]
        [Tooltip("Hierarchy paths of objects whose UdonSharp behaviour follows the weather: it gets _OnWeather, _OnTraffic and _OnThunder")]
        public string[] listeners = new string[0];

        [Tooltip("The listeners play the thunder; the driver plays none")]
        public bool listenersPlayThunder;

        [Header("Quality globals")]
        [Tooltip("The driver sets _UdonDepthOff and _UdonQuality at the start. Off when something else sets them.")]
        public bool setQualityGlobals = true;

        [Tooltip("1: no shader reads the camera's depth texture")]
        public float depthOff = 1f;

        public float quality;
    }
}
