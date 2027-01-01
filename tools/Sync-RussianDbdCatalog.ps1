param(
    [string]$CatalogPath = (Join-Path $PSScriptRoot '..\Assets\dbd-catalog.json')
)

$ErrorActionPreference = 'Stop'
$perkNames = Invoke-RestMethod -Uri 'https://raw.githubusercontent.com/flexeykinDev/dbd-perk-randomizer/main/data/translations.ru.json' -TimeoutSec 30

function ConvertTo-DbdSlug([string]$Value) {
    $normalized = $Value.Replace('&', ' and ').Normalize([Text.NormalizationForm]::FormD)
    $plain = [Text.StringBuilder]::new()
    foreach ($character in $normalized.ToCharArray()) {
        if ([Globalization.CharUnicodeInfo]::GetUnicodeCategory($character) -ne [Globalization.UnicodeCategory]::NonSpacingMark) {
            [void]$plain.Append($character)
        }
    }
    return ([Text.RegularExpressions.Regex]::Replace($plain.ToString().ToLowerInvariant(), '[^a-z0-9]+', '-')).Trim('-')
}

$characterNames = @{
    'Trapper' = 'Охотник'; 'Wraith' = 'Призрак'; 'Hillbilly' = 'Деревенщина'; 'Nurse' = 'Медсестра'
    'Shape' = 'Тень'; 'Hag' = 'Ведьма'; 'Doctor' = 'Доктор'; 'Huntress' = 'Охотница'
    'Cannibal' = 'Каннибал'; 'Nightmare' = 'Кошмар'; 'Pig' = 'Свинья'; 'Clown' = 'Клоун'
    'Spirit' = 'Дух'; 'Legion' = 'Легион'; 'Plague' = 'Чума'; 'Ghost Face' = 'Гоуст Фейс'
    'Demogorgon' = 'Демогоргон'; 'Oni' = 'Они'; 'Deathslinger' = 'Стрелок'; 'Executioner' = 'Палач'
    'Blight' = 'Мор'; 'Twins' = 'Близнецы'; 'Trickster' = 'Трюкач'; 'Nemesis' = 'Немезис'
    'Cenobite' = 'Сенобит'; 'Artist' = 'Художница'; 'Onryō' = 'Онрё'; 'Dredge' = 'Грязь'
    'Mastermind' = 'Кукловод'; 'Knight' = 'Рыцарь'; 'Skull Merchant' = 'Торговка черепами'; 'Singularity' = 'Сингулярность'
    'Xenomorph' = 'Ксеноморф'; 'Good Guy' = 'Хороший Парень'; 'Unknown' = 'Неведомое'; 'Lich' = 'Лич'
    'Dark Lord' = 'Темный Властелин'; 'Houndmaster' = 'Егерь'; 'Ghoul' = 'Гуль'; 'Animatronic' = 'Аниматроник'
    'Krasue' = 'Красу'; 'First' = 'Первый'; 'Slasher' = 'Слэшер'; 'Judgment' = 'Правосудие'

    'Dwight Fairfield' = 'Дуайт Фэйрфилд'; 'Meg Thomas' = 'Мэг Томас'; 'Claudette Morel' = 'Клодетт Морель'; 'Jake Park' = 'Джейк Парк'
    'Nea Karlsson' = 'Нея Карлссон'; 'Laurie Strode' = 'Лори Строуд'; 'Ace Visconti' = 'Эйс Висконти'; 'William "Bill" Overbeck' = 'Уильям «Билл» Овербек'
    'Feng Min' = 'Фенг Мин'; 'David King' = 'Дэвид Кинг'; 'Quentin Smith' = 'Квентин Смит'; 'Detective David Tapp' = 'Детектив Дэвид Тэпп'
    'Kate Denson' = 'Кейт Денсон'; 'Adam Francis' = 'Адам Фрэнсис'; 'Jeffrey "Jeff" Johansen' = 'Джеффри «Джефф» Йохансен'; 'Jane Romero' = 'Джейн Ромеро'
    'Ashley J. Williams' = 'Эшли Дж. Уильямс'; 'Nancy Wheeler' = 'Нэнси Уилер'; 'Steve Harrington' = 'Стив Харрингтон'; 'Yui Kimura' = 'Юи Кимура'
    'Zarina Kassir' = 'Зарина Кассир'; 'Cheryl Mason' = 'Шерил Мейсон'; 'Felix Richter' = 'Феликс Рихтер'; 'Élodie Rakoto' = 'Элоди Ракото'
    'Lee Yun-jin' = 'Юнчин Ли'; 'Jill Valentine' = 'Джилл Валентайн'; 'Leon Scott Kennedy' = 'Леон Скотт Кеннеди'; 'Mikaela Reid' = 'Микаэла Рид'
    'Jonah Vasquez' = 'Хонас Васкес'; 'Yoichi Asakawa' = 'Ёити Асакава'; 'Haddie Kaur' = 'Хэдди Каур'; 'Ada Wong' = 'Ада Вонг'
    'Rebecca Chambers' = 'Ребекка Чемберс'; 'Vittorio Toscano' = 'Витторио Тоскано'; 'Thalita Lyra' = 'Талита Лира'; 'Renato Lyra' = 'Ренато Лира'
    'Gabriel Soma' = 'Габриэль Сома'; 'Nicolas Cage' = 'Николас Кейдж'; 'Ellen Ripley' = 'Эллен Рипли'; 'Alan Wake' = 'Алан Уэйк'
    'Sable Ward' = 'Сейбл Уорд'; 'Aestri Yazar & Baermar Uraz' = 'Аэстри Язар и Бэрмар Ураз'; 'Lara Croft' = 'Лара Крофт'; 'Trevor Belmont' = 'Тревор Бельмонт'
    'Taurie Cain' = 'Тори Кейн'; 'Orela Rose' = 'Орела Роуз'; 'Rick Grimes' = 'Рик Граймс'; 'Michonne Grimes' = 'Мишон Граймс'
    'Vee Boonyasak' = 'Ви Буньясак'; 'Dustin Henderson' = 'Дастин Хендерсон'; 'Eleven' = 'Одиннадцать'; 'Kwon Tae-young' = 'Квон Тэён'
    'Shane Wiigwaas' = 'Шейн Вигваас'; 'Aurora Stardotter' = 'Аврора Стардоттер'
}

$catalog = Get-Content -LiteralPath $CatalogPath -Raw -Encoding UTF8 | ConvertFrom-Json
foreach ($entry in @($catalog.killers) + @($catalog.survivors)) {
    if ($characterNames.ContainsKey($entry.name)) { $entry.name = $characterNames[$entry.name] }
}
foreach ($entry in @($catalog.killerPerks) + @($catalog.survivorPerks)) {
    $slug = ConvertTo-DbdSlug $entry.name
    $property = $perkNames.PSObject.Properties[$slug]
    if ($null -ne $property -and -not [string]::IsNullOrWhiteSpace([string]$property.Value)) { $entry.name = [string]$property.Value }
}

$json = $catalog | ConvertTo-Json -Depth 8
[IO.File]::WriteAllText((Resolve-Path -LiteralPath $CatalogPath), $json, [Text.UTF8Encoding]::new($false))

$allNames = @($catalog.killers) + @($catalog.survivors) + @($catalog.killerPerks) + @($catalog.survivorPerks)
$english = @($allNames | Where-Object { $_.name -match '[A-Za-z]{3}' })
[pscustomobject]@{
    Characters = @($catalog.killers).Count + @($catalog.survivors).Count
    Perks = @($catalog.killerPerks).Count + @($catalog.survivorPerks).Count
    RemainingEnglish = $english.Count
}
