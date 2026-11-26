namespace YG
{
    public partial class SavesYG
    {
        public int bestScore;
        public int runCount;

        /// <summary>
        /// Полный снимок локального прогресса игры (XP, монеты, покупки,
        /// прокачка, мастерство, скины, достижения, миссии, рекорды и т.д.).
        /// Сериализуется в JSON и синхронизируется через облачные сохранения
        /// Яндекс Игр вместе с bestScore/runCount.
        /// </summary>
        public string gameProgress;
    }
}