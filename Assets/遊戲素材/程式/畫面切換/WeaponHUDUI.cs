using UnityEngine;
using UnityEngine.UI;

namespace PilgrimOfSin
{
    /// <summary>
    /// 武器 HUD。
    /// 掛在各 Boss 場景的 WeaponHUD Canvas 上。
    /// 自動找到場景中的 PlayerController 並訂閱 OnWeaponSwitched 事件。
    /// </summary>
    public class WeaponHUDUI : MonoBehaviour
    {
        [Header("武器圖標（順序：鉛筆/畫筆/調色刀/調色盤）")]
        [SerializeField] private Image[] _weaponImages = new Image[4];

        [Header("一般狀態 Sprites（未選中）")]
        [SerializeField] private Sprite[] _normalSprites = new Sprite[4];

        [Header("選擇狀態 Sprites（已選中）")]
        [SerializeField] private Sprite[] _selectedSprites = new Sprite[4];

        private static readonly Color LockedTint = new Color(0.35f, 0.35f, 0.35f, 0.6f);

        private StateMachine.PlayerController _player;
        private Color[] _baseColors;   // 場景裡原本設定的圖示顏色，鎖住時在這個基礎上調暗

        private void Start()
        {
            _baseColors = new Color[_weaponImages.Length];
            for (int i = 0; i < _weaponImages.Length; i++)
                _baseColors[i] = _weaponImages[i] != null ? _weaponImages[i].color : Color.white;

            _player = FindFirstObjectByType<StateMachine.PlayerController>();
            if (_player == null) return;

            _player.OnWeaponSwitched += Refresh;
            Refresh(_player.Combat?.CurrentWeaponIndex ?? 1);
        }

        private void OnDestroy()
        {
            if (_player != null)
                _player.OnWeaponSwitched -= Refresh;
        }

        private void Refresh(int weaponIndex)
        {
            for (int i = 0; i < _weaponImages.Length; i++)
            {
                if (_weaponImages[i] == null) continue;
                bool isSelected = (i + 1 == weaponIndex);
                _weaponImages[i].sprite = isSelected ? _selectedSprites[i] : _normalSprites[i];
                // 這階段鎖住的武器（見 WeaponLock）：圖示變暗，讓玩家知道現在切不過去
                _weaponImages[i].color = StateMachine.WeaponLock.IsLocked(i + 1) ? _baseColors[i] * LockedTint : _baseColors[i];
            }
        }
    }
}
