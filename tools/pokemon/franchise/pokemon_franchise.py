"""The proposed Pokémon franchise as data: which items, in which categories, in which views (Phase 7.4). Pure data, no I/O.
Everything is identified by provider IDs (TMDb), never by Jellyfin item IDs, so the same spec builds in the isolated instance and in production."""

SERIES = {  # key -> TMDb tv id
    "main": 60572,          # Pokémon (Ash's anime), seasons 1-25
    "chronicles": 13230,    # Pokémon Chronicles, 16 episodes
    "origins": 61295,       # Pokémon Origins, 4 episodes
    "generations": 67882,   # Pokémon Generations, 18 episodes
    "concierge": 221301,    # Pokémon Concierge, 4 episodes
}

# TMDb movie id -> (continuity, category). continuity decides placement in the narrative view.
#   original   Ash's anime continuity (anchored between episodes in the narrative view)
#   alternate  re-imagined / parallel continuity films
#   standalone separate production (live action)
MOVIES = {
    10228: ("original", "Movie"),    # The First Movie
    33376: ("original", "Short"),    # Pikachu's Vacation (with the First Movie)
    36897: ("original", "Special"),  # Mewtwo Returns (TV special)
    12599: ("original", "Movie"),    # Movie 2000
    36756: ("original", "Short"),    # Pikachu's Rescue Adventure
    10991: ("original", "Movie"),    # Pokémon 3
    36753: ("original", "Short"),    # Pikachu & Pichu
    12600: ("original", "Movie"),    # 4Ever
    33875: ("original", "Movie"),    # Heroes
    36218: ("original", "Movie"),    # Jirachi
    34065: ("original", "Movie"),    # Destiny Deoxys
    34067: ("original", "Movie"),    # Lucario
    137773: ("original", "Special"), # The Mastermind of Mirage Pokémon (TV special)
    16808: ("original", "Movie"),    # Ranger and the Temple of the Sea
    25961: ("original", "Movie"),    # Rise of Darkrai
    47292: ("original", "Movie"),    # Giratina
    39057: ("original", "Movie"),    # Arceus
    50087: ("original", "Movie"),    # Zoroark
    115223: ("original", "Movie"),   # Black - Victini and Reshiram
    88557: ("original", "Movie"),    # White - Victini and Zekrom
    150213: ("original", "Movie"),   # Kyurem
    227679: ("original", "Movie"),   # Genesect
    377909: ("original", "Short"),   # Eevee & Friends
    303903: ("original", "Movie"),   # Diancie
    332485: ("original", "Short"),   # Pikachu, What's This Key?
    350499: ("original", "Movie"),   # Hoopa
    389621: ("original", "Short"),   # Pikachu and the Pokémon Music Squad
    382190: ("original", "Movie"),   # Volcanion
    436931: ("alternate", "Movie"),  # I Choose You!
    494407: ("alternate", "Movie"),  # The Power of Us
    571891: ("alternate", "Movie"),  # Mewtwo Strikes Back - Evolution
    662708: ("alternate", "Movie"),  # Secrets of the Jungle
    447404: ("standalone", "Movie"), # Detective Pikachu (live action)
}

RELEASE_VIEW = "Release order"
NARRATIVE_VIEW = "Ash's story (provisional order)"
GROUP_ALTERNATE = "Alternate Continuity"
GROUP_STANDALONE = "Standalone Productions"

# Descriptive names for the first (only) season section of each supplementary series, in both views.
SECTION_NAMES = {"chronicles": "Pokémon Chronicles", "origins": "Pokémon Origins", "generations": "Pokémon Generations", "concierge": "Pokémon Concierge"}
