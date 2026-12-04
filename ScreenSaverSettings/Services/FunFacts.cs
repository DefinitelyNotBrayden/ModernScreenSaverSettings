namespace ScreenSaverSettings.Services;

/// <summary>Short, well-established "Did you know?" facts for the Messages style.</summary>
public static class FunFacts
{
    public static IReadOnlyList<string> All { get; } = new[]
    {
        // Space
        "Light from the Sun takes about 8 minutes to reach Earth.",
        "A day on Venus is longer than its year.",
        "Venus is the hottest planet, even though Mercury is closer to the Sun.",
        "Jupiter is so big that all the other planets could fit inside it.",
        "Saturn is less dense than water.",
        "Olympus Mons on Mars is about two and a half times as tall as Mount Everest.",
        "The Moon drifts about 3.8 centimetres farther from Earth every year.",
        "The International Space Station circles Earth about every 90 minutes, so astronauts see around 16 sunrises a day.",
        "A teaspoon of neutron star would weigh about a billion tonnes.",
        "There are more trees on Earth than stars in the Milky Way.",

        // Earth
        "The Pacific Ocean is bigger than all of Earth's land put together.",
        "Antarctica is the largest desert in the world.",
        "Mount Everest grows a few millimetres taller every year.",
        "The Sahara was green, with lakes and grasslands, less than 10,000 years ago.",
        "Earth's inner core is about as hot as the surface of the Sun.",
        "Lightning is about five times hotter than the surface of the Sun.",
        "Most of the ocean floor has never been mapped in high detail.",

        // Nature
        "Sharks have been around longer than trees.",
        "Octopuses have three hearts and blue blood.",
        "Hummingbirds can fly backwards.",
        "Sea otters hold hands while they sleep so they don't drift apart.",
        "Butterflies taste with their feet.",
        "Wombat poop is cube-shaped.",
        "Koalas can sleep up to 20 hours a day.",
        "Some kinds of bamboo can grow almost a metre in a single day.",
        "Bananas are berries, but strawberries aren't.",
        "A group of flamingos is called a flamboyance.",
        "Tardigrades are tiny animals that have survived being exposed to outer space.",
        "Blue whales are the largest animals known to have ever lived.",

        // Science
        "Sound travels about four times faster through water than through air.",
        "At its triple point, water can boil and freeze at the same time.",
        "The Eiffel Tower can be up to 15 centimetres taller in summer, because the iron expands in the heat.",
        "Diamonds and pencil graphite are both made of pure carbon.",
        "Glass is made mostly from sand.",

        // The human body
        "Your brain has about 86 billion nerve cells.",
        "Your heart beats about 100,000 times a day.",
        "Babies are born with nearly 300 bones. Adults have 206, because some fuse together.",
        "Your stomach gets a new lining every few days.",

        // History
        "Oxford University is older than the Aztec Empire.",
        "Cleopatra lived closer in time to the Moon landing than to the building of the Great Pyramid.",
        "The shortest war in history, between Britain and Zanzibar in 1896, lasted under an hour.",
        "In 1947, engineers found a real moth stuck in a computer at Harvard, and taped it in the logbook as the first actual \"bug\".",
    };
}
