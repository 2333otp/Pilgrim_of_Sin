using System.Collections;
using UnityEngine;
using UnityEngine.Audio;

namespace PilgrimOfSin.StateMachine
{
    /// <summary>主角配音的種類，決定跟正在講的那句衝突時誰讓誰。</summary>
    public enum PlayerVoiceKind
    {
        Shout,  // 喊聲（哈、哼）：有台詞正在講就不喊
        Line,   // 台詞：同一招的台詞還在講就不重講；別招的會淡出前一句
        Forced, // 大招、受傷、死亡：一定會講
    }

    /// <summary>
    /// 主角專用的配音播放器：同一時間只會有一句配音，換句時前一句快速淡出。
    /// 規則（正在講 → 接下來要講）：
    ///   台詞 → 同一招的台詞：不重講，讓原本那句講完（避免一直重複開頭）
    ///   台詞 → 喊聲：不喊
    ///   台詞 → 別招的台詞：前一句淡出，換新的
    ///   喊聲 → 任何聲音：換新的
    ///   任何聲音 → 大招／受傷／死亡：前一句淡出，一定會講
    /// </summary>
    public class PlayerVoicePlayer
    {
        private const float FadeSeconds = 0.1f;

        private readonly MonoBehaviour _host;
        private readonly AudioSource[] _sources = new AudioSource[2]; // 兩個輪流用：一個淡出、一個播新的
        private readonly Coroutine[] _fades = new Coroutine[2];
        private int _current;
        private PlayerVoiceKind _kind;
        private object _owner; // 正在講的是哪一招

        public PlayerVoicePlayer(MonoBehaviour host) => _host = host;

        public bool IsSpeaking => _sources[_current] != null && _sources[_current].isPlaying;
        public AudioClip CurrentClip => IsSpeaking ? _sources[_current].clip : null;

        /// <summary>照規則判斷現在能不能講。</summary>
        public bool CanSpeak(object owner, PlayerVoiceKind kind)
        {
            if (kind == PlayerVoiceKind.Forced || !IsSpeaking || _kind == PlayerVoiceKind.Shout) return true;
            if (kind == PlayerVoiceKind.Shout) return false;
            return !ReferenceEquals(_owner, owner);
        }

        public void Speak(AudioClip clip, float volume, object owner, PlayerVoiceKind kind, AudioMixerGroup mixer)
        {
            if (clip == null || !CanSpeak(owner, kind)) return;

            if (IsSpeaking) _fades[_current] = _host.StartCoroutine(FadeOut(_sources[_current]));
            _current = 1 - _current;

            if (_fades[_current] != null) _host.StopCoroutine(_fades[_current]); // 這個還在淡出就直接收掉
            _fades[_current] = null;

            var source = GetSource(_current);
            source.Stop();
            source.clip = clip;
            source.volume = volume;
            source.outputAudioMixerGroup = mixer;
            source.Play();
            _owner = owner;
            _kind = kind;
        }

        private AudioSource GetSource(int i)
        {
            if (_sources[i] != null) return _sources[i];
            var go = new GameObject($"[Voice_{i}]");
            go.transform.SetParent(_host.transform, false);
            var source = go.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.loop = false;
            source.spatialBlend = 0f;
            return _sources[i] = source;
        }

        // 用不受 timeScale 影響的時間：頓幀時也要照樣淡出
        private static IEnumerator FadeOut(AudioSource source)
        {
            float start = source.volume;
            for (float t = 0f; t < FadeSeconds; t += Time.unscaledDeltaTime)
            {
                source.volume = start * (1f - t / FadeSeconds);
                yield return null;
            }
            source.Stop();
        }
    }
}
