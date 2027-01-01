namespace Moonlithe;

internal static partial class Countries
{
    // Code | name | English name | latitude | longitude | other spellings and cities found in server names.
    // The point marks the capital or the usual data centre, not the geometric centre.
    const string Table="""
        AD|Андорра|Andorra|42.5|1.5|
        AE|ОАЭ|United Arab Emirates|25.2|55.3|Эмираты,Emirates,UAE,Дубай,Dubai,Абу-Даби,Abu Dhabi,Fujairah
        AF|Афганистан|Afghanistan|34.5|69.2|
        AL|Албания|Albania|41.3|19.8|Тирана,Tirana
        AM|Армения|Armenia|40.2|44.5|Ереван,Yerevan
        AO|Ангола|Angola|-8.8|13.2|
        AR|Аргентина|Argentina|-34.6|-58.4|Буэнос-Айрес,Buenos Aires
        AT|Австрия|Austria|48.2|16.4|Вена,Vienna
        AU|Австралия|Australia|-33.9|151.2|Сидней,Sydney,Мельбурн,Melbourne
        AZ|Азербайджан|Azerbaijan|40.4|49.9|Баку,Baku
        BA|Босния и Герцеговина|Bosnia and Herzegovina|43.9|18.4|Босния,Bosnia,Сараево,Sarajevo
        BD|Бангладеш|Bangladesh|23.8|90.4|
        BE|Бельгия|Belgium|50.8|4.4|Брюссель,Brussels
        BG|Болгария|Bulgaria|42.7|23.3|София,Sofia
        BH|Бахрейн|Bahrain|26.1|50.6|Manama
        BM|Бермуды|Bermuda|32.3|-64.8|Бермудские острова,Гамильтон
        BN|Бруней|Brunei|4.9|114.9|
        BO|Боливия|Bolivia|-16.5|-68.1|
        BR|Бразилия|Brazil|-23.5|-46.6|Сан-Паулу,Sao Paulo
        BS|Багамы|Bahamas|25.0|-77.3|Багамские острова,Нассау,Nassau
        BY|Беларусь|Belarus|53.9|27.6|Белоруссия,Минск,Minsk
        CA|Канада|Canada|45.4|-75.7|Торонто,Toronto,Монреаль,Montreal,Ванкувер,Vancouver
        CH|Швейцария|Switzerland|47.4|8.5|Цюрих,Zurich,Женева,Geneva
        CL|Чили|Chile|-33.4|-70.7|Сантьяго,Santiago
        CM|Камерун|Cameroon|4.1|9.7|Дуала,Douala
        CN|Китай|China|39.9|116.4|Пекин,Beijing,Шанхай,Shanghai,Гуанчжоу,Guangzhou
        CO|Колумбия|Colombia|4.7|-74.1|Богота,Bogota
        CR|Коста-Рика|Costa Rica|9.9|-84.1|
        CU|Куба|Cuba|23.1|-82.4|
        CY|Кипр|Cyprus|35.2|33.4|Никосия,Nicosia,Лимасол,Limassol
        CZ|Чехия|Czechia|50.1|14.4|Czech,Прага,Prague
        DE|Германия|Germany|50.1|8.7|Deutschland,Франкфурт,Frankfurt,Берлин,Berlin,Мюнхен,Munich,Нюрнберг,Nuremberg,Falkenstein,Дюссельдорф,Dusseldorf
        DK|Дания|Denmark|55.7|12.6|Копенгаген,Copenhagen
        DO|Доминикана|Dominican Rep.|18.5|-69.9|Dominican
        DZ|Алжир|Algeria|36.8|3.1|
        EC|Эквадор|Ecuador|-0.2|-78.5|
        EE|Эстония|Estonia|59.4|24.7|Таллин,Tallinn
        EG|Египет|Egypt|30.0|31.2|Каир,Cairo
        ES|Испания|Spain|40.4|-3.7|Мадрид,Madrid,Барселона,Barcelona
        ET|Эфиопия|Ethiopia|9.0|38.7|
        EU|Европа|Europe|50.8|9.5|Евросоюз
        FI|Финляндия|Finland|60.2|24.9|Хельсинки,Helsinki
        FR|Франция|France|48.9|2.4|Париж,Paris,Марсель,Marseille,Страсбург,Strasbourg,Roubaix,Gravelines
        GB|Великобритания|United Kingdom|51.5|-0.1|Британия,Англия,Britain,England,Лондон,London,Манчестер,Manchester
        GE|Грузия|Georgia|41.7|44.8|Тбилиси,Tbilisi
        GH|Гана|Ghana|5.6|-0.2|
        GI|Гибралтар|Gibraltar|36.1|-5.4|
        GL|Гренландия|Greenland|64.2|-51.7|Нуук,Nuuk
        GR|Греция|Greece|38.0|23.7|Афины,Athens
        GT|Гватемала|Guatemala|14.6|-90.5|
        HK|Гонконг|Hong Kong|22.3|114.2|HongKong,Гон-Конг
        HR|Хорватия|Croatia|45.8|16.0|Загреб,Zagreb
        HU|Венгрия|Hungary|47.5|19.0|Будапешт,Budapest
        ID|Индонезия|Indonesia|-6.2|106.8|Джакарта,Jakarta
        IE|Ирландия|Ireland|53.3|-6.3|Дублин,Dublin
        IL|Израиль|Israel|32.1|34.8|Тель-Авив,Tel Aviv
        IM|Остров Мэн|Isle of Man|54.2|-4.5|
        IN|Индия|India|19.1|72.9|Мумбаи,Mumbai,Дели,Delhi,Бангалор,Bangalore
        IQ|Ирак|Iraq|33.3|44.4|
        IR|Иран|Iran|35.7|51.4|Тегеран,Tehran
        IS|Исландия|Iceland|64.1|-21.9|Рейкьявик,Reykjavik
        IT|Италия|Italy|45.5|9.2|Милан,Milan,Рим,Rome,Палермо,Palermo
        JM|Ямайка|Jamaica|18.0|-76.8|Кингстон
        JO|Иордания|Jordan|31.9|35.9|
        JP|Япония|Japan|35.7|139.7|Токио,Tokyo,Осака,Osaka
        KE|Кения|Kenya|-1.3|36.8|Найроби,Nairobi
        KG|Киргизия|Kyrgyzstan|42.9|74.6|Кыргызстан,Бишкек,Bishkek
        KH|Камбоджа|Cambodia|11.6|104.9|
        KP|Северная Корея|North Korea|39.0|125.8|КНДР,DPRK,Пхеньян,Pyongyang
        KR|Южная Корея|South Korea|37.6|127.0|Корея,Korea,Сеул,Seoul
        KW|Кувейт|Kuwait|29.4|48.0|
        KY|Каймановы острова|Cayman Islands|19.3|-81.4|Кайманы
        KZ|Казахстан|Kazakhstan|43.2|76.9|Алматы,Almaty,Алма-Ата,Астана,Astana
        LA|Лаос|Laos|18.0|102.6|Вьентьян,Vientiane
        LB|Ливан|Lebanon|33.9|35.5|
        LI|Лихтенштейн|Liechtenstein|47.1|9.5|
        LK|Шри-Ланка|Sri Lanka|6.9|79.9|
        LT|Литва|Lithuania|54.7|25.3|Вильнюс,Vilnius,Каунас,Kaunas,Шяуляй,Siauliai
        LU|Люксембург|Luxembourg|49.6|6.1|
        LV|Латвия|Latvia|56.9|24.1|Рига,Riga
        MA|Марокко|Morocco|33.6|-7.6|
        MC|Монако|Monaco|43.7|7.4|
        MD|Молдова|Moldova|47.0|28.8|Молдавия,Кишинёв,Кишинев,Chisinau
        ME|Черногория|Montenegro|42.4|19.3|Подгорица,Podgorica
        MK|Северная Македония|Macedonia|42.0|21.4|Македония,Скопье,Skopje
        MM|Мьянма|Myanmar|16.8|96.2|
        MN|Монголия|Mongolia|47.9|106.9|
        MO|Макао|Macao|22.2|113.5|Macau
        MT|Мальта|Malta|35.9|14.5|
        MU|Маврикий|Mauritius|-20.2|57.5|
        MX|Мексика|Mexico|19.4|-99.1|Мехико,Mexico City,Queretaro
        MY|Малайзия|Malaysia|3.1|101.7|Куала-Лумпур,Kuala Lumpur
        NG|Нигерия|Nigeria|6.5|3.4|Лагос,Lagos
        NL|Нидерланды|Netherlands|52.4|4.9|Голландия,Holland,Амстердам,Amsterdam,Роттердам,Rotterdam,Naaldwijk
        NO|Норвегия|Norway|59.9|10.8|Осло,Oslo
        NP|Непал|Nepal|27.7|85.3|
        NZ|Новая Зеландия|New Zealand|-36.8|174.8|Окленд,Auckland
        OM|Оман|Oman|23.6|58.4|
        PA|Панама|Panama|9.0|-79.5|
        PE|Перу|Peru|-12.0|-77.0|Лима,Lima
        PH|Филиппины|Philippines|14.6|121.0|Манила,Manila
        PK|Пакистан|Pakistan|24.9|67.0|Карачи,Karachi
        PL|Польша|Poland|52.2|21.0|Варшава,Warsaw,Краков,Krakow
        PR|Пуэрто-Рико|Puerto Rico|18.5|-66.1|
        PS|Палестина|Palestine|31.9|35.2|
        PT|Португалия|Portugal|38.7|-9.1|Лиссабон,Lisbon
        PY|Парагвай|Paraguay|-25.3|-57.6|
        QA|Катар|Qatar|25.3|51.5|Доха,Doha
        RO|Румыния|Romania|44.4|26.1|Бухарест,Bucharest
        RS|Сербия|Serbia|44.8|20.5|Белград,Belgrade
        RU|Россия|Russia|55.8|37.6|Russian,РФ,Москва,Moscow,Санкт-Петербург,Petersburg,Питер,СПб,Новосибирск,Novosibirsk,Екатеринбург,Yekaterinburg
        SA|Саудовская Аравия|Saudi Arabia|24.7|46.7|Эр-Рияд,Riyadh,Джидда,Jeddah
        SC|Сейшелы|Seychelles|-4.6|55.5|
        SE|Швеция|Sweden|59.3|18.1|Стокгольм,Stockholm
        SG|Сингапур|Singapore|1.35|103.8|
        SI|Словения|Slovenia|46.1|14.5|Любляна,Ljubljana
        SK|Словакия|Slovakia|48.1|17.1|Братислава,Bratislava
        SO|Сомали|Somalia|2.0|45.3|Могадишо,Mogadishu
        SY|Сирия|Syria|33.5|36.3|
        TH|Таиланд|Thailand|13.8|100.5|Тайланд,Бангкок,Bangkok
        TJ|Таджикистан|Tajikistan|38.6|68.8|Душанбе,Dushanbe
        TM|Туркмения|Turkmenistan|37.9|58.4|Туркменистан,Ашхабад
        TN|Тунис|Tunisia|36.8|10.2|
        TR|Турция|Turkey|41.0|28.9|Türkiye,Turkiye,Стамбул,Istanbul,Анкара,Ankara,Измир,Izmir
        TW|Тайвань|Taiwan|25.0|121.6|Тайбэй,Taipei
        TZ|Танзания|Tanzania|-6.8|39.3|
        UA|Украина|Ukraine|50.4|30.5|Киев,Kyiv,Kiev
        US|США|United States of America|39.5|-98.4|USA,United States,Америка,America,Нью-Йорк,New York,Лос-Анджелес,Los Angeles,Майами,Miami,Чикаго,Chicago,Даллас,Dallas,Сиэтл,Seattle,Ashburn,Вашингтон,Atlanta,Phoenix,San Jose,Silicon Valley,Denver,Buffalo,Kansas,Las Vegas
        UY|Уругвай|Uruguay|-34.9|-56.2|
        UZ|Узбекистан|Uzbekistan|41.3|69.3|Ташкент,Tashkent
        VE|Венесуэла|Venezuela|10.5|-66.9|
        VN|Вьетнам|Vietnam|21.0|105.8|Ханой,Hanoi,Хошимин,Ho Chi Minh
        YE|Йемен|Yemen|15.4|44.2|Сана
        ZA|ЮАР|South Africa|-26.2|28.0|Йоханнесбург,Johannesburg,Кейптаун,Cape Town
        """;
}
