internal sealed partial class IconArt
{
    const string Night = "122239";

    public void Familiar()
    {
        // A small familiar climbing out of a monitor.
        Path("M109,190 H147 L154,224 Q181,224 181,237 Q181,243 174,243 H82 Q75,243 75,237 Q75,224 102,224 Z", Night);
        if (!tiny) Path("M113,209 H143 L147,227 H109Z", "30465F", "587489");
        Box(5, 53, 246, 161, 31, Night);
        Box(15, 62, 226, 139, 22, "29536D", "187674");
        if (!small)
        {
            Path("M21,149 V85 Q21,68 39,68 H197 Q81,80 21,149 Z", "3C687F");
            Dot(128, 207, 5, 2.5, "7CF4CC");
        }
        // Ears break the top edge of the display.
        Path("M51,98 Q34,40 48,15 Q55,4 70,11 Q95,22 109,46 Q131,41 151,47 Q166,25 191,13 Q207,5 214,21 Q222,48 206,97 C232,146 202,183 128,183 C57,183 23,148 51,98Z", Night);
        Path("M64,99 Q49,51 58,23 Q80,28 103,61 Q126,54 156,61 Q174,33 202,24 Q208,56 193,100 C215,141 189,169 128,169 C67,169 41,141 64,99Z", "DAFFF1", "53E0BC");
        if (!tiny)
        {
            Path("M70,80 Q63,61 65,40 Q82,48 91,65Z", "FE8F88");
            Path("M168,65 Q181,47 195,41 Q196,61 187,81Z", "FE8F88");
            Path("M109,60 Q127,56 146,60 L140,77 Q137,83 133,77 L128,68 L122,78 Q118,83 115,77Z","57D6B6");
        }
        // Eyes and muzzle
        Dot(91, 112, tiny ? 15 : 11, tiny ? 19 : 16, Night);
        Dot(165, 112, tiny ? 15 : 11, tiny ? 19 : 16, Night);
        if (!tiny)
        {
            Dot(88, 105, 3.5, 4, "FFFFFF");
            Dot(162, 105, 3.5, 4, "FFFFFF");
            Dot(75, 135, 10, 5, "FC9998");
            Dot(181, 135, 10, 5, "FC9998");
        }
        Path("M116,124 Q116,120 128,120 Q140,120 140,124 Q140,130 128,137 Q116,130 116,124Z", Night);
        if (!small) Path("M126,132 C123,144 116,143 111,139 Q105,136 107,143 C112,151 123,150 128,144 C134,151 144,151 149,143 Q150,137 145,140 C137,144 133,142 130,132Z",Night);
        foreach (int x in new[] { 78, 178 })
        {
            Box(x-33,159,66,62,27,Night);
            Box(x-23,169,46,41,18,"E0FFF3","79E5BF");
            if (!small)
                foreach (int dx in new[] { -7, 7 }) Box(x+dx-2,194,4,16,2,"42BAA6");
        }
        Star(222, 74, small ? 31 : 27,"FFCE60");
        if (!small) Star(32, 131, 13,"FFE99C");
    }
}
