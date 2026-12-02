using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

public class Stats : MonoBehaviour {
    
    public int health = 200;
    public int power = 0;
    public int attackDamage = 100;
    public int defense = 0;

    public GameObject camera;
    public GameObject stats;


    public Image hearts;
    public Sprite fullHeart;
    public Sprite heart190;
    public Sprite heart180;
    public Sprite heart170;
    public Sprite heart160;
    public Sprite heart150;
    public Sprite heart140;
    public Sprite heart130;
    public Sprite heart120;
    public Sprite heart110;
    public Sprite heart100;
    public Sprite heart90;
    public Sprite heart80;
    public Sprite heart70;
    public Sprite heart60;
    public Sprite heart50;
    public Sprite heart40;
    public Sprite heart30;
    public Sprite heart20;
    public Sprite heart10;
    public Sprite emptyHeart;

    public Image powers;
    public Sprite fullPower;
    public Sprite power75;
    public Sprite power50;
    public Sprite power25;
    public Sprite emptyPower;

    public static Stats instance;
    public TextMeshProUGUI textDamage;
    public TextMeshProUGUI textDefense;
    public GameObject sonidoMuerte;
    public GameObject sonidoDaño;

    private bool deathRecorded = false;
    private SpriteHurtFlash hurtFlash;

    public const int FuryChargeLimit = 4;
    public bool IsFuryReady => power >= FuryChargeLimit;
    public bool CanAttack => health > 0 && !deathRecorded && Time.timeScale > 0f;
    public event System.Action<int> FuryChargeChanged;
    public event System.Action FuryConsumed;

    private void Awake() {
        hurtFlash = GetComponent<SpriteHurtFlash>();
        ResetFury();
    }

    // Start is called before the first frame update
    void Start() {
        BindHudDisplays();
        if(instance == null) {
            instance = this;
        }

        if(hearts == null && gameObject.scene.name == "Scene_3") {
            hearts = GameObject.Find("Estadisticas/Mobile Safe Area/Stats/Health Frame/Health")?.GetComponent<Image>();
        }

        // Cogemos los datos guardados de las otras escenas
        if ((int)PlayerPrefs.GetInt("AttackDamage", 0) >= 100) {
            this.attackDamage = (int)PlayerPrefs.GetInt("AttackDamage", 0);
        }
        this.defense = (int)PlayerPrefs.GetInt("Defense", 0);
        // Actualiza los contadores 
        UpdateStatText();
    }

    // Update is called once per frame
    void Update() {
        // Actualiza los contadores 
        UpdateStatText();

        if (hearts != null) {
            switch (health) {
            case int n when (n >= 200):            hearts.sprite = fullHeart; break;
            case int n when (n >= 190 && n < 200): hearts.sprite = heart190; break;
            case int n when (n >= 180 && n < 190): hearts.sprite = heart180; break;
            case int n when (n >= 170 && n < 180): hearts.sprite = heart170; break;
            case int n when (n >= 160 && n < 170): hearts.sprite = heart160; break;
            case int n when (n >= 150 && n < 160): hearts.sprite = heart150; break;
            case int n when (n >= 140 && n < 150): hearts.sprite = heart140; break;
            case int n when (n >= 130 && n < 140): hearts.sprite = heart130; break;
            case int n when (n >= 120 && n < 130): hearts.sprite = heart120; break;
            case int n when (n >= 110 && n < 120): hearts.sprite = heart110; break;
            case int n when (n >= 100 && n < 110): hearts.sprite = heart100; break;
            case int n when (n >= 90 && n < 100):  hearts.sprite = heart90; break;
            case int n when (n >= 80 && n < 90):   hearts.sprite = heart80; break;
            case int n when (n >= 70 && n <= 80):  hearts.sprite = heart70; break;
            case int n when (n >= 60 && n < 70):   hearts.sprite = heart60; break;
            case int n when (n >= 50 && n < 60):   hearts.sprite = heart50; break;
            case int n when (n >= 40 && n < 50):   hearts.sprite = heart40; break;
            case int n when (n >= 30 && n < 40):   hearts.sprite = heart30; break;
            case int n when (n >= 20 && n < 30):   hearts.sprite = heart20; break;
            case int n when (n >= 10 && n < 20):   hearts.sprite = heart10; break;
            case int n when (n < 10):              hearts.sprite = emptyHeart; break;
            }
        }

        RefreshFuryBar();

    }

    private void BindHudDisplays() {
        if (hearts != null && powers != null && textDamage != null && textDefense != null) return;

        foreach (GameObject root in gameObject.scene.GetRootGameObjects()) {
            if (root.name != "Estadisticas" && root.name != "OpenWorldHud") continue;

            if (hearts == null) {
                foreach (Image image in root.GetComponentsInChildren<Image>(true)) {
                    if (image.name != "Health") continue;
                    hearts = image;
                    break;
                }
            }

            if (powers == null) {
                powers = root.transform.Find("Mobile Safe Area/Stats/Power Frame/Power")?.GetComponent<Image>();
            }

            if (textDamage != null && textDefense != null) continue;

            Transform statRow = root.transform.Find("Mobile Safe Area/Stats/Stat Row");
            if (statRow == null) continue;

            if (textDamage == null) {
                textDamage = statRow.Find("Damage Text (TMP)")?.GetComponent<TextMeshProUGUI>();
            }
            if (textDefense == null) {
                textDefense = statRow.Find("Defense Text (TMP)")?.GetComponent<TextMeshProUGUI>();
            }
        }
    }

    private void UpdateStatText() {
        if (textDamage != null) {
            textDamage.text = "+" + attackDamage.ToString();
        }
        if (textDefense != null) {
            textDefense.text = "+" + defense.ToString();
        }
    }

    public void ApplyDamage(int amount, string cause, bool ignoresDefense = false) {
        if(deathRecorded || amount <= 0) {
            return;
        }

        int healthBefore = health;
        int actualDamage = ignoresDefense ? amount : Mathf.Max(0, amount - defense);
        health = Mathf.Max(0, health - actualDamage);

        if(actualDamage > 0) {
            hurtFlash?.Flash();
        }

        if(actualDamage > 0 && !ignoresDefense && sonidoDaño != null) {
            OneShotAudioPool.Play(sonidoDaño, transform.position);
        }

        if(healthBefore > 0 && health == 0) {
            GetComponentInParent<SpikeRecovery>()?.ResetRecovery();
            deathRecorded = true;
            ResetFury();
            HandleDeath(string.IsNullOrWhiteSpace(cause) ? "unknown" : cause, healthBefore);
        }
    }

    public void takeDamage(int value, string causeOfDeath = "enemy_contact") {
        ApplyDamage(value, causeOfDeath);
    }

    public void takeTrueDamage(int value, string causeOfDeath = "environmental") {
        ApplyDamage(value, causeOfDeath, true);
    }

    public void takePower(int value) {
        SetFuryCharge(power + value);
    }

    public int GetSwordDamage() {
        return IsFuryReady ? Mathf.FloorToInt(attackDamage * 1.5f) : attackDamage;
    }

    public void RegisterSuccessfulSwordHit() {
        if (IsFuryReady) {
            SetFuryCharge(0);
            FuryConsumed?.Invoke();
        } else {
            SetFuryCharge(power + 1);
        }
    }

    public void ResetFury() {
        SetFuryCharge(0);
    }

    private void SetFuryCharge(int value) {
        int next = Mathf.Clamp(value, 0, FuryChargeLimit);
        bool changed = next != power;
        power = next;
        RefreshFuryBar();
        if (changed) FuryChargeChanged?.Invoke(power);
    }

    private void RefreshFuryBar() {
        if (powers == null) return;
        switch (power) {
            case 4: powers.sprite = fullPower; break;
            case 3: powers.sprite = power75; break;
            case 2: powers.sprite = power50; break;
            case 1: powers.sprite = power25; break;
            default: powers.sprite = emptyPower; break;
        }
    }

    public int getHealth() {
        return this.health;
    }

    public int getPower() {
        return this.power;
    }

    public void setHealth(int value) {
        this.health += value;
        if(this.health >= 200) {
            this.health = 200;
        }
    }

    public void CompleteRevive(int restoredHealth = 200) {
        health = Mathf.Clamp(restoredHealth, 1, 200);
        deathRecorded = false;
        ResetFury();

        Animator animator = GetComponent<Animator>();
        if(animator != null) {
            animator.SetBool("die", false);
        }

        PlayerController controller = GetComponentInParent<PlayerController>();
        if(controller != null) {
            // Reviving continues from the latest checkpoint rather than from
            // the location where the lethal hit occurred.
            controller.reSpawn();
            controller.Revive();
        }

        if(camera != null) {
            camera.SetActive(false);
        }
        if(stats != null) {
            stats.SetActive(true);
        }
    }

    public void addAttackDamage(int value) {
        this.attackDamage += value;
        PlayerPrefs.SetInt("AttackDamage", attackDamage);
        PlayerPrefs.Save();
    }

    public int getAttackDamage() {
        return this.attackDamage;
    }

    public void addDefense(int value) {
        this.defense += value;
        PlayerPrefs.SetInt("Defense", defense);
        PlayerPrefs.Save();
    }

    private void HandleDeath(string causeOfDeath, int healthBeforeDeath) {
        PlayerController controller = GetComponentInParent<PlayerController>();
        controller?.ReleasePlatformSupport();

        if(GauntletRunTracker.Instance != null) {
            GauntletRunTracker.Instance.RecordPlayerDeath(causeOfDeath, healthBeforeDeath);
        }

        if (GauntletRunTracker.Instance != null
            && GauntletRunTracker.ShouldShowOffer(GauntletRunTracker.Instance.DeathsInCurrentGauntletSession)
            && ReviveOfferPrototype.TryShow(this)) {
            Time.timeScale = 0f;
            return;
        }

        Animator animator = GetComponent<Animator>();
        if(animator != null) {
            animator.SetBool("die", true);
        }

        if(controller != null) {
            controller.isDead();
        }

        if(camera != null) {
            camera.SetActive(true);
        }
        if(stats != null) {
            stats.SetActive(false);
        }
        if(sonidoMuerte != null) {
            OneShotAudioPool.Play(sonidoMuerte, transform.position);
        }
    }
}
