using System;

namespace Anteckna
{
    /// <summary>
    /// Delar en kanals ljud (16 kHz mono PCM16) i yttranden med en enkel energigräns som följer bruset, i ramar om 20 ms.
    /// Talet börjar när tre ramar i rad ligger 10 dB över bruset (och över -48 dB), och de 300 ms före skickas med. Det
    /// slutar efter 800 ms tystnad, vid första pausen efter 30 s, och alltid efter 45 s. Varje yttrande strömmas till
    /// talmotorn medan det pågår: borja när det börjar, ljud för varje ram och sluta när det är slut.
    /// </summary>
    internal sealed class Taldelare
    {
        public const int Hz = 16000;
        public const int Ram = 320;
        const int ForRamar = 15;
        const int SlutRamar = 40;
        const int LangstRamar = 30 * 50;
        const int HardRamar = 45 * 50;
        const int PausEfterLangst = 8;

        readonly string kanal;
        readonly Action<Yttrande> borja;
        readonly Action<byte[]> ljud;
        readonly Action sluta;
        readonly short[] ram = new short[Ram];
        readonly short[][] forRoll = new short[ForRamar][];
        int iRam;
        int forPos, forAntal;
        long ramNr;
        float brus = -55f;
        int over, under, talRamar;
        Yttrande? nu;

        public Taldelare(string kanal, Action<Yttrande> borja, Action<byte[]> ljud, Action sluta)
        {
            this.kanal = kanal;
            this.borja = borja;
            this.ljud = ljud;
            this.sluta = sluta;
            for (int i = 0; i < ForRamar; i++) forRoll[i] = new short[Ram];
        }

        /// <summary>Ljudnivån i den senaste ramen, 0–1, för staplarna.</summary>
        public float Niva { get; private set; }

        /// <summary>Kanalen har haft tal någon gång under samtalet.</summary>
        public bool HarTal { get; private set; }

        /// <summary>Ett yttrande pågår.</summary>
        public bool ITal { get; private set; }

        public void Skriv(ReadOnlySpan<short> pcm)
        {
            foreach (short s in pcm)
            {
                ram[iRam++] = s;
                if (iRam == Ram) { Ramen(); iRam = 0; }
            }
        }

        /// <summary>Avslutar ett pågående yttrande (inspelningen stoppas).</summary>
        public void Stoppa()
        {
            if (ITal) Avsluta();
        }

        void Ramen()
        {
            ramNr++;
            double sum = 0;
            for (int i = 0; i < Ram; i++) sum += (double)ram[i] * ram[i];
            float db = (float)(20 * Math.Log10(Math.Sqrt(sum / Ram) / 32768.0 + 1e-9));
            Niva = Math.Clamp((db + 60f) / 50f, 0f, 1f);
            float grans = Math.Max(brus + 10f, -48f);
            if (!ITal)
            {
                brus = db < brus ? brus * 0.8f + db * 0.2f : brus * 0.995f + db * 0.005f;
                over = db > grans ? over + 1 : 0;
                Array.Copy(ram, forRoll[forPos], Ram);
                forPos = (forPos + 1) % ForRamar;
                forAntal = Math.Min(forAntal + 1, ForRamar);
                if (over >= 3) Borja();
                return;
            }
            Skicka(ram);
            talRamar++;
            under = db < grans - 3 ? under + 1 : 0;
            bool lang = talRamar > LangstRamar && under >= PausEfterLangst;
            if (under >= SlutRamar || lang || talRamar > HardRamar) Avsluta();
        }

        void Borja()
        {
            ITal = true; HarTal = true; under = 0; talRamar = 0;
            double t = (ramNr - forAntal) * Ram / (double)Hz;
            nu = new Yttrande { Kanal = kanal, Start = Math.Max(0, t) };
            borja(nu);
            for (int i = 0; i < forAntal; i++) Skicka(forRoll[(forPos - forAntal + i + ForRamar) % ForRamar]);
            forAntal = 0; over = 0;
        }

        void Skicka(short[] r)
        {
            var b = new byte[Ram * 2];
            Buffer.BlockCopy(r, 0, b, 0, b.Length);
            ljud(b);
        }

        void Avsluta()
        {
            if (nu != null) nu.Slut = (ramNr - under) * Ram / (double)Hz;
            sluta();
            ITal = false; nu = null; under = 0; over = 0;
        }
    }
}
