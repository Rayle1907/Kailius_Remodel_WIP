using UnityEngine;

public class Gem : MonoBehaviour, IRewardPickup {
    public int gemValue = 1;
    public int scoreValue = 15;
    public GameObject sonido;

    private OptionalLootProgress bonusLootOwner;
    public void SetBonusLootOwner(OptionalLootProgress owner) => bonusLootOwner = owner;

    [SerializeField] private bool collected;

    private void Start() {
        if (IsPersistentlyTracked() && GameProgressSave.IsPickupCollected(gameObject, "gem")) {
            gameObject.SetActive(false);
        }
    }

    public bool TryCollect(Stats player) {
        if (collected || player == null || !player.isActiveAndEnabled || !player.CanAttack || ScoreManager.instance == null) {
            return false;
        }

        collected = true;
        if (IsPersistentlyTracked()) GameProgressSave.RecordPickupCollected(gameObject, "gem");
        if (bonusLootOwner != null) bonusLootOwner.RecordCollection(0, gemValue);
        ScoreManager.instance.RecordGemCollection(this);
        ScoreManager.instance.ChangeScore(scoreValue);
        ScoreManager.instance.ChangeScoreGem(gemValue);
        GauntletEarnings.ForScene(gameObject.scene)?.RecordCollection(0, gemValue);
        OneShotAudioPool.Play(sonido, transform.position);
        Destroy(gameObject);
        return true;
    }

    public bool IsPersistentlyTracked() => bonusLootOwner == null && GetComponentInParent<Chest>(true) == null;

    public void OnTriggerEnter2D(Collider2D collision) {
        if (collision.gameObject.CompareTag("Player")) {
            TryCollect(RewardMagnet.ResolvePlayer(collision));
        }

        if (collision.gameObject.CompareTag("Water") && GetComponent<RewardMagnet>() == null) {
            Destroy(gameObject);
        }
    }
}
