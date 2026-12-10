namespace PKForge.App.Services;

/// <summary>French Légendes Z-A Pokédex texts of Pokémon added by the Mega Dimension DLC, which PokeAPI does not have yet. Used only when PokeAPI has no text for that game.</summary>
public static class ZaTexts
{
    public static readonly Dictionary<int, string> French = new()
    {
        [39] = "Quand on le regarde droit dans ses grands yeux ronds, il entonne un chant apaisant qui provoque un sommeil irrésistible.", // Rondoudou
        [41] = "Il dort dans des grottes pendant la journée. Comme il n’a pas d’yeux, il vole en se repérant grâce à ses ultrasons.", // Nosferapti
        [52] = "Il adore tout ce qui brille, particulièrement les pièces de monnaie qu’il ramasse et conserve dans une cachette secrète.", // Miaouss
        [53] = "Souvent perçu comme l’incarnation de l’élégance, ce Pokémon est très admiré. Toutefois, il n’hésite pas à griffer à la moindre contrariété.", // Persian
        [56] = "Ces Pokémon sont toujours en colère. Quand ils repèrent une proie adéquate, ils forment un groupe pour l’attaquer.", // Férosinge
        [104] = "Ce Pokémon orphelin de naissance porte le crâne de sa défunte mère sur la tête. Il ne montre son vrai visage sous aucun prétexte.", // Osselait
        [105] = "Personne ne sait où il a trouvé son os. Selon une rumeur, il existerait un cimetière d’Ossatueur quelque part dans le monde.", // Ossatueur
        [137] = "Ce Pokémon artificiel a été créé grâce à la recherche scientifique. Son programme ne lui permet d'exécuter que des opérations basiques.", // Porygon
        [169] = "Ses crocs sont si acérés que ses proies ne sentent rien quand il les mord. Il peut leur sucer le sang dans l’obscurité sans qu’elles s’en aperçoivent.", // Nostenfer
        [233] = "Cette mise à jour de Porygon a été conçue grâce aux dernières technologies de l’époque, dans le cadre d’un projet de développement de la planète.", // Porygon2
        [325] = "Il bondit en permanence à l’aide de sa queue, qu’il utilise comme un ressort. Ce sont les vibrations de ces bonds qui font battre son cœur.", // Spoink
        [326] = "Ses perles noires amplifient ses pouvoirs psychiques. Il exécute une danse étrange pour contrôler l’esprit de ses ennemis.", // Groret
        [352] = "Il change de couleur pour se fondre dans son environnement, afin de s’approcher furtivement de ses proies. Seul son motif ventral reste visible.", // Kecleon
        [398] = "Grâce aux puissants muscles de ses ailes et de ses pattes, il peut facilement voler tout en agrippant un petit Pokémon.", // Étouraptor
        [474] = "Depuis une mise à jour de son programme, qui lui permet désormais d’opérer à travers les dimensions, il se comporte bizarrement.", // Porygon-Z
        [479] = "Son corps est fait de plasma. Il cause de gros dégâts en infiltrant des appareils électroniques.", // Motisma
        [615] = "Il attrape ses proies à l'aide de sa chaîne faite de cristaux de givre et les gèle à près de -100 °C.", // Hexagel
        [623] = "Son énergie viendrait d’un mécanisme à mouvement perpétuel interne, mais jusqu’à présent, personne n’en a la preuve.", // Golemastoc
        [739] = "Ses robustes pinces sont aussi efficaces pour l’attaque que pour la défense. Les combats de Crabagarre ressemblent à des matchs de boxe.", // Crabagarre
        [740] = "Il frappe toujours avant de réfléchir. Certaines sources attestent qu'un Crabominable aurait un jour repoussé une avalanche à coups de pinces.", // Crabominable
        [769] = "Ce Pokémon est né lorsqu’une âme rancunière s’est incarnée dans un pâté de sable. Il tient énormément à la pelle sur sa tête.", // Bacabouh
        [770] = "On trouve de nombreux ossements sous ses tours, restes de pauvres êtres capturés. Leur énergie a servi à nourrir ce Pokémon.", // Trépassable
        [823] = "Ses ailes, désormais en acier, sont devenues si résistantes qu’il ne craint plus les attaques quand il vole vigoureusement.", // Corvaillus
        [848] = "Par un procédé chimique, il change son poison en électricité. L’intensité du courant est faible, mais peut engourdir un ennemi.", // Toxizap
        [863] = "Ce Pokémon est mentionné dans d’innombrables récits héroïques pour sa force incomparable en combat, et pourtant, il vit au milieu des ordures.", // Berserkatt
        [934] = "Le sel que l’on peut extraire du corps des Gigansel possède des propriétés curatives et s’avère utile pour rester en bonne santé.", // Gigansel
        [935] = "Depuis très longtemps, les êtres humains apprécient ce Pokémon pour sa faculté à manipuler le feu.", // Charbambin
        [936] = "Bien qu’il ait juré fidélité à son Dresseur ou à sa Dresseuse, il s’entraîne seul et sans relâche pour apprendre à maîtriser son énergie Psy.", // Carmadura
        [942] = "Ces Pokémon forment des meutes solidaires. Ils affichent un regard méchant pour intimider leurs adversaires.", // Grondogue
        [943] = "Malgré son apparence, il est d’un naturel gentil. Cependant, si sa famille est en danger, il est sans pitié et pourchasse la menace pour l’éliminer.", // Dogrino
        [944] = "Il se défend contre ses adversaires en utilisant sa salive toxique et ses incisives complètement disproportionnées par rapport à son petit corps.", // Gribouraigne
        [951] = "La substance piquante dans son corps semble être à l’origine de ses brusques sautes d’humeur. Quand quelque chose lui déplaît, il mord.", // Pimito
        [952] = "Chaque tête possède des aptitudes au combat et un caractère différents, mais lorsqu’elles doivent combattre, leur synergie est parfaite.", // Scovilain
        [957] = "Ce Pokémon se fabrique un marteau sur mesure en assemblant des outils et fragments de métal trouvés dans les mines.", // Forgerette
        [958] = "Il arrive que ce Pokémon se rende dans les villages pour fouiller les ateliers et les réserves à la recherche de métaux.", // Forgella
        [959] = "Ces Pokémon dirigent souvent des groupes de Forgerette et leur enseignent comment frapper le métal pour bien le façonner.", // Forgelina
        [967] = "L’énergie qu’il emmagasine dans le fanon sous sa gorge lui permet de parcourir de longues distances en transportant quelqu’un sur son dos.", // Motorizard
        [969] = "Ce Pokémon s’accroche à la voûte des grottes. Pour se défendre, il frappe ses adversaires avec son bourgeon gorgé d’une substance toxique.", // Germéclat
        [970] = "Il fait éclore une grande fleur composée d’une substance toxique, et repousse ses adversaires en s’alliant avec les Germéclat.", // Floréclat
        [971] = "Il adore faire le fou et s’amuser. Il frotte son pelage contre les autres afin d’aspirer toute leur énergie vitale et ne laisse qu’une carcasse desséchée.", // Toutombe
        [972] = "Les Tomberro sont devenus des Pokémon Spectre après avoir passé de nombreuses années à protéger la tombe de leurs défunts maîtres.", // Tomberro
        [973] = "Une volée de Flamenroule peut dépasser les dix mille individus. Leurs mouvements synchronisés offrent un spectacle majestueux.", // Flamenroule
        [977] = "Ce Pokémon massif est si puissant que lorsqu’il s’agite, il provoque des tsunamis. En revanche, il n’est pas très doué pour chasser ses proies.", // Oyacata
        [979] = "Il a évolué en Courrousinge grâce à une utilisation acharnée de la même capacité, à tel point que les veines sur son front ont failli exploser.", // Courrousinge
        [996] = "Il est doté d’une crête dorsale qui peut geler l’air en convertissant la chaleur des capacités Feu en énergie de type Glace.", // Frigodo
        [997] = "Ce Pokémon s’arme d’un masque de glace et de lames sur sa crête, puis s’élance sur ses adversaires avec agilité pour les lacérer.", // Cryodo
        [998] = "Son souffle glacial peut solidifier la lave en un instant. Il s’en sert pour geler ses ennemis, puis les fait voler en éclats d’un coup de queue.", // Glaivodo
        [999] = "Ce Pokémon vit caché dans un coffre robuste qui lui octroie une solide défense, mais dont le poids gêne ses déplacements.", // Mordudor
    };
}
