using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using TMPro;

public class ScoreManager : MonoBehaviour {
    public static ScoreManager instance;
    public TextMeshProUGUI Score;
    public TextMeshProUGUI textScore;
    public TextMeshProUGUI textCoins;
    public TextMeshProUGUI textGems;
    public TextMeshProUGUI textStars;

    private int score;
    private int scoreCoins;
    private int scoreGems;
    private int scoreStars;
    private int sceneCoinsCollected;
    private bool sceneStarCollected;
    private int sceneCoinsAvailable;
    private int sceneGemsCollected;
    private int sceneGemsAvailable;
    private readonly HashSet<Coin> placedCoins = new HashSet<Coin>();
    private readonly HashSet<Gem> placedGems = new HashSet<Gem>();

    private void Awake() {
        if (GauntletHealthDropRules.IsGauntletScene(gameObject.scene.name)) return;

        foreach (GameObject root in gameObject.scene.GetRootGameObjects()) {
            foreach (TextMeshProUGUI text in root.GetComponentsInChildren<TextMeshProUGUI>(true)) {
                if (textCoins == null && text.gameObject.name == "Coins Text (TMP)") textCoins = text;
                if (textGems == null && text.gameObject.name == "Gems Text (TMP)") textGems = text;
            }

            foreach (Coin coin in root.GetComponentsInChildren<Coin>(true)) {
                if (coin.GetComponentInParent<Chest>(true) != null) continue;
                if (coin.IsPersistentlyTracked()) {
                    sceneCoinsAvailable++;
                    if (GameProgressSave.IsPickupCollected(coin.gameObject, "coin")) sceneCoinsCollected++;
                    else placedCoins.Add(coin);
                }
            }
            foreach (Gem gem in root.GetComponentsInChildren<Gem>(true)) {
                if (gem.GetComponentInParent<Chest>(true) != null) continue;
                if (gem.IsPersistentlyTracked()) {
                    sceneGemsAvailable++;
                    if (GameProgressSave.IsPickupCollected(gem.gameObject, "gem")) sceneGemsCollected++;
                    else placedGems.Add(gem);
                }
            }

            foreach (Star star in root.GetComponentsInChildren<Star>(true)) {
                if (GameProgressSave.IsPickupCollected(star.gameObject, "star")) sceneStarCollected = true;
            }
        }
    }

    private void OnEnable() {
        if (instance == null) instance = this;
    }

    private void OnDestroy() {
        if (instance == this) instance = null;
    }

    // Start is called before the first frame update
    void Start() {
        if(instance == null) {
            instance = this;
        }

        this.score = (int)PlayerPrefs.GetInt("Score", 0);
        this.scoreCoins = (int)PlayerPrefs.GetInt("ScoreCoins", 0);
        this.scoreGems = (int)PlayerPrefs.GetInt("ScoreGems", 0);
        this.scoreStars = (int)PlayerPrefs.GetInt("ScoreStars", 0);

       
        UpdateScoreText();
    }

    public void RecordCoinCollection(Coin coin) {
        if (coin == null || !placedCoins.Remove(coin)) return;
        sceneCoinsCollected++;
        UpdateScoreText();
    }

    public void RecordGemCollection(Gem gem) {
        if (gem == null || !placedGems.Remove(gem)) return;
        sceneGemsCollected++;
        UpdateScoreText();
    }

    public void ChangeScore(int scoreValue) {
        score += scoreValue;
        UpdateScoreText();

        PlayerPrefs.SetInt("Score", score);
        PlayerPrefs.Save();
    }

    public void ChangeScoreCoin(int coinValue) {
        scoreCoins += coinValue;
        UpdateScoreText();
        PlayerPrefs.SetInt("ScoreCoins", scoreCoins);
        PlayerPrefs.Save();
    }

    public void ChangeScoreGem(int gemValue) {
        scoreGems += gemValue;
        UpdateScoreText();
        PlayerPrefs.SetInt("ScoreGems", scoreGems);
        PlayerPrefs.Save();
    }

    public void ChangeScoreStar(int starsValue) {
        sceneStarCollected = true;
        scoreStars += starsValue;
        UpdateScoreText();
        PlayerPrefs.SetInt("ScoreStars", scoreStars);
        PlayerPrefs.Save();
    }

    private void UpdateScoreText() {
        if (Score != null) {
            Score.text = "" + score.ToString();
        }
        if (textScore != null) {
            textScore.text = "" + score.ToString();
        }
        if (textCoins != null && !GauntletHealthDropRules.IsGauntletScene(gameObject.scene.name)) {
            textCoins.text = sceneCoinsCollected + "/" + sceneCoinsAvailable;
        }
        if (textGems != null && !GauntletHealthDropRules.IsGauntletScene(gameObject.scene.name)) {
            textGems.text = sceneGemsCollected + "/" + sceneGemsAvailable;
        }
        if (textStars != null) {
            textStars.text = GauntletHealthDropRules.IsGauntletScene(gameObject.scene.name)
                ? scoreStars + "/3"
                : sceneStarCollected ? "1/1" : "0/1";
        }
    }

    public int getScoreTotal() {
        return this.score;
    }

    public int getScoreStars() {
        return this.scoreStars;
    }
}
