using Duckov.UI;
using ItemStatsSystem;
using System;
using System.IO;
using System.Reflection;
using UnityEngine;

namespace DuckovBetterDash
{
    [System.Serializable]
    public class ModConfig
    {
        public float recoverInterval = 8.0f;
        public float recoverRatePerSec = 10.0f;
    }

    public class ModBehaviour : Duckov.Modding.ModBehaviour
    {
        // ================= 配置 =================
        private string configPath = string.Empty;
        private string configDirectory = string.Empty;
        private string configFileName = "DuckovBetterDashConfig.json";
        private ModConfig config = new ModConfig();

        // ================= 文件监视器 =================
        private FileSystemWatcher? fileWatcher;
        private bool configNeedsReload = false;
        private float timeSinceConfigChanged = 0f;
        private const float CONFIG_RELOAD_DELAY = 0.5f; // 延迟加载，避免文件写入未完成

        // ================= 状态 =================
        private float timeSinceLastCombatAction = 0f;
        private bool inCombat = false;

        // ================= 反射字段缓存 =================
        private FieldInfo? staminaField;
        private bool reflectionInitialized = false;
        private bool reflectionFailed = false;

        // ================= Mod 生命周期 =================

        protected override void OnAfterSetup()
        {
            try
            {
                // 初始化配置文件路径
                configDirectory = Application.persistentDataPath;
                configPath = Path.Combine(configDirectory, configFileName);

                // 验证路径有效性
                if (string.IsNullOrEmpty(configPath) || string.IsNullOrEmpty(configDirectory))
                {
                    Debug.LogError("[BetterDash] Invalid config path!");
                    return;
                }

                Debug.Log($"[BetterDash] Config path: {configPath}");
                LoadConfig();

                // 初始化文件监视器
                InitFileWatcher();

                // 监听全局受伤事件
                Health.OnHurt += OnGlobalHurt;

                Debug.Log("[BetterDash] Mod initialized successfully");
            }
            catch (Exception e)
            {
                Debug.LogError($"[BetterDash] Failed to initialize: {e}");
            }
        }

        protected override void OnBeforeDeactivate()
        {
            try
            {
                // 清理事件监听
                Health.OnHurt -= OnGlobalHurt;

                // 清理文件监视器
                DisposeFileWatcher();

                Debug.Log("[BetterDash] Mod deactivated");
            }
            catch (Exception e)
            {
                Debug.LogError($"[BetterDash] Error during deactivation: {e}");
            }
        }

        // ================= 文件监视器 =================

        private void InitFileWatcher()
        {
            try
            {
                // 确保目录存在
                if (!Directory.Exists(configDirectory))
                {
                    Debug.LogWarning($"[BetterDash] Config directory does not exist: {configDirectory}");
                    return;
                }

                fileWatcher = new FileSystemWatcher
                {
                    Path = configDirectory,
                    Filter = configFileName,
                    NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName,
                    EnableRaisingEvents = true
                };

                // 监听文件变化事件
                fileWatcher.Changed += OnConfigFileChanged;
                fileWatcher.Created += OnConfigFileChanged;
                fileWatcher.Renamed += OnConfigFileRenamed;

                Debug.Log("[BetterDash] FileSystemWatcher initialized");
            }
            catch (Exception e)
            {
                Debug.LogError($"[BetterDash] Failed to initialize FileSystemWatcher: {e}");
            }
        }

        private void DisposeFileWatcher()
        {
            if (fileWatcher != null)
            {
                try
                {
                    fileWatcher.Changed -= OnConfigFileChanged;
                    fileWatcher.Created -= OnConfigFileChanged;
                    fileWatcher.Renamed -= OnConfigFileRenamed;
                    fileWatcher.EnableRaisingEvents = false;
                    fileWatcher.Dispose();
                    fileWatcher = null;
                    Debug.Log("[BetterDash] FileSystemWatcher disposed");
                }
                catch (Exception e)
                {
                    Debug.LogError($"[BetterDash] Error disposing FileSystemWatcher: {e}");
                }
            }
        }

        private void OnConfigFileChanged(object sender, FileSystemEventArgs e)
        {
            try
            {
                // 标记需要重载，但不立即执行（在主线程的Update中执行）
                configNeedsReload = true;
                timeSinceConfigChanged = 0f;
                Debug.Log($"[BetterDash] Config file change detected: {e.ChangeType}");
            }
            catch (Exception ex)
            {
                Debug.LogError($"[BetterDash] Error in OnConfigFileChanged: {ex}");
            }
        }

        private void OnConfigFileRenamed(object sender, RenamedEventArgs e)
        {
            try
            {
                Debug.Log($"[BetterDash] Config file renamed: {e.OldName} -> {e.Name}");
                if (e.Name == configFileName)
                {
                    configNeedsReload = true;
                    timeSinceConfigChanged = 0f;
                }
            }
            catch (Exception ex)
            {
                Debug.LogError($"[BetterDash] Error in OnConfigFileRenamed: {ex}");
            }
        }

        // ================= 核心逻辑 =================

        private void LoadConfig()
        {
            if (string.IsNullOrEmpty(configPath))
            {
                Debug.LogError("[BetterDash] Config path is null or empty");
                return;
            }

            try
            {
                if (File.Exists(configPath))
                {
                    // 重试机制，防止文件被占用
                    string json = string.Empty;
                    int retryCount = 0;
                    const int maxRetries = 3;

                    while (retryCount < maxRetries)
                    {
                        try
                        {
                            json = File.ReadAllText(configPath);
                            break;
                        }
                        catch (IOException)
                        {
                            retryCount++;
                            if (retryCount >= maxRetries)
                            {
                                throw;
                            }
                            System.Threading.Thread.Sleep(100); // 等待100ms后重试
                        }
                    }

                    if (string.IsNullOrEmpty(json))
                    {
                        Debug.LogWarning("[BetterDash] Config file is empty");
                        CreateDefaultConfig();
                        return;
                    }

                    ModConfig? loadedConfig = JsonUtility.FromJson<ModConfig>(json);

                    if (loadedConfig != null)
                    {
                        config = loadedConfig;
                        Debug.Log($"[BetterDash] Config loaded: recoverInterval={config.recoverInterval}s, recoverRate={config.recoverRatePerSec}/s");
                    }
                    else
                    {
                        Debug.LogWarning("[BetterDash] Failed to parse config, using default");
                        CreateDefaultConfig();
                    }
                }
                else
                {
                    Debug.Log("[BetterDash] Config file not found, creating default");
                    CreateDefaultConfig();
                }
            }
            catch (Exception e)
            {
                Debug.LogError($"[BetterDash] Failed to load config: {e}");
                // 不创建默认配置，保留当前配置
            }
        }

        private void CreateDefaultConfig()
        {
            config = new ModConfig();
            SaveConfig();
            Debug.Log("[BetterDash] Default config created");
        }

        private void SaveConfig()
        {
            if (string.IsNullOrEmpty(configPath))
            {
                Debug.LogError("[BetterDash] Cannot save config: path is null or empty");
                return;
            }

            if (config == null)
            {
                Debug.LogError("[BetterDash] Cannot save config: config is null");
                return;
            }

            try
            {
                // 临时禁用文件监视器，避免触发自己的保存事件
                if (fileWatcher != null)
                {
                    fileWatcher.EnableRaisingEvents = false;
                }

                string json = JsonUtility.ToJson(config, true);
                File.WriteAllText(configPath, json);
                Debug.Log("[BetterDash] Config saved successfully");
            }
            catch (Exception e)
            {
                Debug.LogError($"[BetterDash] Failed to save config: {e}");
            }
            finally
            {
                // 重新启用文件监视器
                if (fileWatcher != null)
                {
                    fileWatcher.EnableRaisingEvents = true;
                }
            }
        }

        private void OnGlobalHurt(Health health, DamageInfo info)
        {
            try
            {
                CharacterMainControl main = CharacterMainControl.Main;
                if (main == null) return;

                // 如果主角参与了这次伤害事件，重置战斗计时
                if (info.fromCharacter == main || health.IsMainCharacterHealth)
                {
                    EnterCombat();
                }
            }
            catch (Exception e)
            {
                Debug.LogError($"[BetterDash] Error in OnGlobalHurt: {e}");
            }
        }

        private void EnterCombat()
        {
            timeSinceLastCombatAction = 0f;
            inCombat = true;
        }

        private void Update()
        {
            try
            {
                // 处理配置重载（在主线程中执行）
                if (configNeedsReload)
                {
                    timeSinceConfigChanged += Time.deltaTime;

                    // 延迟加载，确保文件写入完成
                    if (timeSinceConfigChanged >= CONFIG_RELOAD_DELAY)
                    {
                        LoadConfig();
                        configNeedsReload = false;
                        timeSinceConfigChanged = 0f;
                    }
                }

                // 基础检查
                if (!LevelManager.LevelInited
                    || CharacterMainControl.Main == null
                    || config == null)
                    return;

                // 确保反射初始化 (用于回耐)
                if (!reflectionInitialized && !reflectionFailed)
                {
                    InitReflection();
                }

                // 战斗状态逻辑
                if (inCombat)
                {
                    timeSinceLastCombatAction += Time.deltaTime;

                    // 如果超过设定时间没有战斗动作，视为脱战
                    if (timeSinceLastCombatAction >= config.recoverInterval)
                    {
                        inCombat = false;
                        Debug.Log("[BetterDash] Exited combat, stamina recovery started");
                    }
                }
                else
                {
                    // 脱战状态下，持续回耐
                    if (reflectionInitialized && !reflectionFailed)
                    {
                        RecoverStamina();
                    }
                }
            }
            catch (Exception e)
            {
                Debug.LogError($"[BetterDash] Error in Update: {e}");
            }
        }

        private void InitReflection()
        {
            if (reflectionInitialized || reflectionFailed) return;

            try
            {
                staminaField = typeof(CharacterMainControl).GetField(
                    "currentStamina",
                    BindingFlags.NonPublic | BindingFlags.Instance
                );

                if (staminaField != null)
                {
                    reflectionInitialized = true;
                    Debug.Log("[BetterDash] Reflection initialized successfully");
                }
                else
                {
                    reflectionFailed = true;
                    Debug.LogError("[BetterDash] Failed to find 'currentStamina' field! Stamina recovery will not work.");
                }
            }
            catch (Exception e)
            {
                reflectionFailed = true;
                Debug.LogError($"[BetterDash] Reflection initialization failed: {e}");
            }
        }

        private void RecoverStamina()
        {
            if (staminaField == null || config == null) return;

            try
            {
                CharacterMainControl main = CharacterMainControl.Main;
                if (main == null) return;

                // 获取当前耐力值
                object? currentValObj = staminaField.GetValue(main);
                if (currentValObj == null) return;

                float currentVal = (float)currentValObj;
                float maxVal = main.MaxStamina;

                // 如果未满，则恢复
                if (currentVal < maxVal)
                {
                    float newVal = currentVal + (config.recoverRatePerSec * Time.deltaTime);
                    newVal = Mathf.Min(newVal, maxVal);
                    staminaField.SetValue(main, newVal);
                }
            }
            catch (InvalidCastException e)
            {
                Debug.LogError($"[BetterDash] Type mismatch in RecoverStamina: {e}");
                reflectionFailed = true;
            }
            catch (Exception e)
            {
                Debug.LogError($"[BetterDash] Error in RecoverStamina: {e}");
            }
        }
    }
}
