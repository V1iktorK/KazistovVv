using UnityEngine;
using UnityEngine.UI;          // для Button, Dropdown, Slider, Toggle, InputField
using UnityEngine.SceneManagement; // если понадобится
using System.IO;              // для File, Path
using System;                 // для Convert, но не обязательно
// SettingsMenu.cs
/// <summary>
/// УСТАРЕЛО (S44, 30.10.2026). Мёртвый код: ни где не создаётся и не вызывается (проверено S44 30.10.2026). Настройки — KvSettingsView.
/// Оставлено помеченным, а не удалено: правило проекта — сначала метка с причиной, удаление отдельным решением.
/// </summary>
[System.Obsolete("Мёртвый код: ни где не создаётся и не вызывается (проверено S44 30.10.2026). Настройки — KvSettingsView.")]
public class SettingsMenu : MonoBehaviour
{
    [SerializeField] private SettingsData settings;
    
    // --- Вкладки ---
    [SerializeField] private GameObject[] tabContents;
    [SerializeField] private Button[] tabButtons;
    
    // --- Элементы UI: Ввод ---
    [SerializeField] private Dropdown inputDeviceDropdown;
    [SerializeField] private Slider mouseSensSlider;
    [SerializeField] private Slider gamepadSensSlider;
    [SerializeField] private Toggle invertYToggle;
    
    // --- Элементы UI: Робот ---
    [SerializeField] private Slider robotSpeedSlider;
    [SerializeField] private Toggle collisionToggle;
    [SerializeField] private Slider safetyZoneSlider;
    [SerializeField] private Toggle trajectoryPreviewToggle;
    
    // --- Элементы UI: Графика ---
    [SerializeField] private Dropdown qualityDropdown;
    [SerializeField] private Toggle vSyncToggle;
    [SerializeField] private Slider targetFPSSlider;
    [SerializeField] private Toggle showFPSToggle;
    [SerializeField] private Slider vrFOVSlider;
    
    // --- Элементы UI: Сеть ---
    [SerializeField] private InputField robotIPField;
    [SerializeField] private InputField robotPortField;
    [SerializeField] private Toggle useROSToggle;
    [SerializeField] private InputField rosIPField;
    [SerializeField] private InputField rosPortField;
    
    // --- Элементы UI: Звук ---
    [SerializeField] private Slider masterVolSlider;
    [SerializeField] private Slider sfxVolSlider;
    [SerializeField] private Slider musicVolSlider;
    [SerializeField] private Toggle hapticToggle;
    
    // --- Элементы UI: Общие ---
    [SerializeField] private Dropdown languageDropdown;
    [SerializeField] private InputField savePathField;
    [SerializeField] private Toggle autoSaveToggle;
    [SerializeField] private Toggle tutorialToggle;
    
    private string saveFilePath;
    
    void Start()
    {
        saveFilePath = Path.Combine(Application.persistentDataPath, "settings.json");
        LoadSettings();
        SetupUI();
        ShowTab(0); // Показать первую вкладку
    }
    
    private bool uiInitialized = false;

    void SetupUI()
        {
        if (uiInitialized) return;
        uiInitialized = true;
        
        // Ввод
        inputDeviceDropdown.value = (int)settings.preferredDevice;
        inputDeviceDropdown.onValueChanged.AddListener(v => {
            // P3-9 (11.11.2026). ЧТО БЫЛО. Оба присваивания делали СЫРОЙ каст значения
            // выпадающего списка: `(InputDeviceType)v` и `(InputManager.InputDevice)v`. То есть
            // «номер строки в списке» превращался в устройство ввода по совпадению чисел, хотя
            // для этого в проекте есть конвертеры — и они были мертвы.
            // ЧЕМ ЭТО ГРОЗИЛО. Перестановка строк в списке или элемента в перечислении молча
            // включала не тот провайдер ввода (например, MR вместо геймпада) — без исключения,
            // без строки в журнале; оператор просто оставался без управления.
            // ТЕПЕРЬ номер строки → `InputDeviceType` → ЯВНЫЙ конвертер → устройство `InputManager`.
            InputDeviceType chosen = (InputDeviceType)Mathf.Clamp(
                v, (int)InputDeviceType.KeyboardMouse, (int)InputDeviceType.AR);
            settings.preferredDevice = chosen;
            InputManager manager = InputManager.Instance;
            if (manager != null) manager.SetInputDevice(chosen.ToInputManagerDevice());
        });
        
        mouseSensSlider.value = settings.mouseSensitivity;
        mouseSensSlider.onValueChanged.AddListener(v => settings.mouseSensitivity = v);
        
        gamepadSensSlider.value = settings.gamepadSensitivity;
        gamepadSensSlider.onValueChanged.AddListener(v => settings.gamepadSensitivity = v);
        
        invertYToggle.isOn = settings.invertY;
        invertYToggle.onValueChanged.AddListener(v => settings.invertY = v);
        
        // Робот
        robotSpeedSlider.value = settings.robotSpeed;
        robotSpeedSlider.onValueChanged.AddListener(v => settings.robotSpeed = v);
        
        collisionToggle.isOn = settings.collisionDetection;
        collisionToggle.onValueChanged.AddListener(v => settings.collisionDetection = v);
        
        safetyZoneSlider.value = settings.safetyZoneRadius;
        safetyZoneSlider.onValueChanged.AddListener(v => settings.safetyZoneRadius = v);
        
        trajectoryPreviewToggle.isOn = settings.showTrajectoryPreview;
        trajectoryPreviewToggle.onValueChanged.AddListener(v => settings.showTrajectoryPreview = v);
        
        // Графика
        qualityDropdown.value = settings.qualityLevel;
        qualityDropdown.onValueChanged.AddListener(v => {
            settings.qualityLevel = v;
            QualitySettings.SetQualityLevel(v);
        });
        
        vSyncToggle.isOn = settings.vSync;
        vSyncToggle.onValueChanged.AddListener(v => {
            settings.vSync = v;
            QualitySettings.vSyncCount = v ? 1 : 0;
        });
        
        targetFPSSlider.value = settings.targetFPS;
        targetFPSSlider.onValueChanged.AddListener(v => {
            settings.targetFPS = (int)v;
            Application.targetFrameRate = (int)v;
        });
        
        showFPSToggle.isOn = settings.showFPS;
        showFPSToggle.onValueChanged.AddListener(v => settings.showFPS = v);
        
        vrFOVSlider.value = settings.vrFOV;
        vrFOVSlider.onValueChanged.AddListener(v => settings.vrFOV = (int)v);
        
        // Сеть
        robotIPField.text = settings.robotIP;
        robotIPField.onEndEdit.AddListener(v => settings.robotIP = v);
        
        robotPortField.text = settings.robotPort.ToString();
        robotPortField.onEndEdit.AddListener(v => int.TryParse(v, out settings.robotPort));
        
        useROSToggle.isOn = settings.useROS;
        useROSToggle.onValueChanged.AddListener(v => settings.useROS = v);
        
        rosIPField.text = settings.rosBridgeIP;
        rosIPField.onEndEdit.AddListener(v => settings.rosBridgeIP = v);
        
        rosPortField.text = settings.rosBridgePort.ToString();
        rosPortField.onEndEdit.AddListener(v => int.TryParse(v, out settings.rosBridgePort));
        
        // Звук
        masterVolSlider.value = settings.masterVolume;
        masterVolSlider.onValueChanged.AddListener(v => {
            settings.masterVolume = v;
            AudioListener.volume = v;
        });
        
        sfxVolSlider.value = settings.sfxVolume;
        sfxVolSlider.onValueChanged.AddListener(v => settings.sfxVolume = v);
        
        musicVolSlider.value = settings.musicVolume;
        musicVolSlider.onValueChanged.AddListener(v => settings.musicVolume = v);
        
        hapticToggle.isOn = settings.hapticFeedback;
        hapticToggle.onValueChanged.AddListener(v => settings.hapticFeedback = v);
        
        // Общие
        languageDropdown.value = settings.language == "ru" ? 0 : 1; // 0-ru, 1-en
        languageDropdown.onValueChanged.AddListener(v => settings.language = v == 0 ? "ru" : "en");
        
        savePathField.text = settings.trajectorySavePath;
        savePathField.onEndEdit.AddListener(v => settings.trajectorySavePath = v);
        
        autoSaveToggle.isOn = settings.autoSaveTrajectory;
        autoSaveToggle.onValueChanged.AddListener(v => settings.autoSaveTrajectory = v);
        
        tutorialToggle.isOn = settings.showTutorialOnStart;
        tutorialToggle.onValueChanged.AddListener(v => settings.showTutorialOnStart = v);
        
    }
    
    public void ShowTab(int index)
    {
        for (int i = 0; i < tabContents.Length; i++)
            tabContents[i].SetActive(i == index);
            
        for (int i = 0; i < tabButtons.Length; i++)
        {
            var colors = tabButtons[i].colors;
            colors.normalColor = (i == index) ? new Color(0.2f, 0.6f, 1f) : Color.white;
            tabButtons[i].colors = colors;
        }
    }
    
    public void SaveSettings()
    {
        // ЗАЩИТА ЗАПИСИ (финальный пул «3 блокера»). ЧТО БЫЛО: `File.WriteAllText` без try/catch —
        // неверный путь из настроек, недоступный диск или занятый файл роняли вызов исключением,
        // оператор видел только падение без причины. ТЕПЕРЬ отказ логируется и показывается
        // оператору на плашке ошибок, а сам вызов всегда завершается спокойно.
        try
        {
            string json = JsonUtility.ToJson(settings, true);
            File.WriteAllText(saveFilePath, json);
            Debug.Log($"[Settings] Сохранено: {saveFilePath}");
        }
        catch (Exception e)
        {
            ReportFailure("сохранение настроек", "Настройки не сохранены", e);
        }
    }
    
    public void LoadSettings()
    {
        if (!File.Exists(saveFilePath))
        {
            Debug.Log("[Settings] Используются значения по умолчанию");
            return;
        }

        // ЗАЩИТА ЧТЕНИЯ + ВАЛИДАЦИЯ JSON (финальный пул «3 блокера»). ЧТО БЫЛО: `ReadAllText` +
        // `FromJsonOverwrite` без try/catch: обрезанный/битый файл (запись оборвана при выключении)
        // ронял загрузку исключением, а непроверенное применение оставляло бы в настройках
        // полустарые значения. ТЕПЕРЬ JSON сначала разбирается в ПРОБНЫЙ объект: исключение на
        // этом шаге означает «файл повреждён», к настройкам не применяется НИ ОДНО поле, дальше —
        // откат к дефолтам и сообщение оператору.
        try
        {
            string json = File.ReadAllText(saveFilePath);

            SettingsData probe = ScriptableObject.CreateInstance<SettingsData>();
            SettingsData instanceBefore = SettingsData.Instance;
            try
            {
                JsonUtility.FromJsonOverwrite(json, probe);   // бросает ArgumentException на битом JSON
            }
            finally
            {
                // Пробный объект не имеет права остаться источником настроек (ловушка P1-8).
                if (SettingsData.Instance == probe) SettingsData.Instance = instanceBefore;
                DestroyImmediate(probe);
            }

            JsonUtility.FromJsonOverwrite(json, settings);    // проверенный JSON — применяется целиком
            Debug.Log("[Settings] Загружено из файла");
        }
        catch (Exception e)
        {
            // ОТКАТ НА ДЕФОЛТЫ: повреждённый файл не должен оставлять полустарые значения —
            // оператор получает заводские настройки и видит причину на плашке ошибок.
            ApplyDefaults();
            ReportFailure("загрузка настроек", "Настройки не загружены", e);
        }
    }

    /// <summary>
    /// ЗАВОДСКИЕ ЗНАЧЕНИЯ В `settings` — та же логика, что у `ResetToDefaults`, но без UI и без
    /// записи в файл (нужна при отказе чтения). Используется и откатом при битом JSON.
    /// Ловушка P1-8 (11.11.2026): временный `fresh` перехватывает статический `Instance`, если тот
    /// пуст, — поэтому сразу после переноса значений он уничтожается, а `Instance` возвращается.
    /// </summary>
    private void ApplyDefaults()
    {
        if (settings == null) return;
        var fresh = ScriptableObject.CreateInstance<SettingsData>();
        try
        {
            JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(fresh), settings);
        }
        finally
        {
            if (fresh != null)
            {
                if (SettingsData.Instance == fresh) SettingsData.Instance = settings;
                DestroyImmediate(fresh);
            }
        }
    }

    /// <summary>
    /// ОДНА ТОЧКА ОТКАЗА ФАЙЛА НАСТРОЕК: причина в журнале как ошибка И на плашке ошибок
    /// оператору (`KvUiStates.ReportError`) — молчаливая потеря настроек запрещена.
    /// </summary>
    private void ReportFailure(string operation, string operatorMessage, Exception e)
    {
        string reason = e.GetType().Name + ": " + e.Message;
        Debug.LogError("[Settings] " + operation + " не выполнено (" + saveFilePath + "): " + reason);
        KazistovVvUI.KvUiStates.ReportError(operatorMessage, reason);
    }
    
    public void ResetToDefaults()
    {
        // Создаём новый ScriptableObject с дефолтами.
        //
        // P1-8 (11.11.2026). ЧТО БЫЛО: временный объект не уничтожался. У `SettingsData` есть
        // `OnEnable`, который ПЕРЕХВАТЫВАЕТ статический `Instance`, если тот пуст, — то есть
        // «сброс настроек» мог сделать источником истины одноразовую копию с заводскими
        // значениями, живущую до конца сессии и невидимую в проекте. После этого скорость робота
        // и прочие настройки молча становились дефолтными (см. `SettingsData.RobotSpeedOrWarn`).
        // ТЕПЕРЬ копия уничтожается сразу после переноса значений (общий метод `ApplyDefaults`).
        ApplyDefaults();
        SetupUI(); // Переинициализируем UI
        SaveSettings();
    }
    
    public void OnBackButton()
    {
        SaveSettings();
        gameObject.SetActive(false);
        // Показать главное меню
    }
}
