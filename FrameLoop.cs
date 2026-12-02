namespace Trazo {

    /// <summary>
    /// Fotogramas al ritmo de la pantalla para las animaciones (la barra al personalizarla, los avisos). Los temporizadores
    /// de Windows no bajan de unos 15 ms, muy poco para pantallas de 120 Hz o más: un hilo espera a cada refresco del
    /// compositor y pide el fotograma al hilo de la ventana, sin acumular fotogramas si alguno se retrasa.
    /// </summary>
    internal sealed class FrameLoop {

        /// <summary>Lo que duran las animaciones de Trazo.</summary>
        public const int DurationMs = 280;

        private readonly Control owner;
        private readonly string name;
        private readonly Action frame;
        private volatile bool running;
        private int pending;

        /// <param name="frame">Se llama en el hilo de <paramref name="owner"/> en cada fotograma, mientras siga en marcha.</param>
        public FrameLoop(Control owner, string name, Action frame) {
            this.owner = owner;
            this.name = name;
            this.frame = frame;
        }

        public void Start() {
            if (running) return;
            running = true;
            new Thread(Loop) { IsBackground = true, Name = name }.Start();
        }

        public void Stop() => running = false;

        /// <summary>Suavizado de las animaciones: arranca rápido y frena al final.</summary>
        public static double EaseOut(double progress) => 1 - Math.Pow(1 - progress, 3);

        private void Loop() {
            while (running) {
                // Sin composición de escritorio DwmFlush no espera: entonces, unos 120 fotogramas por segundo
                if (NativeMethods.DwmFlush() != 0) Thread.Sleep(8);
                if (!running || Interlocked.Exchange(ref pending, 1) == 1) continue;
                try {
                    owner.BeginInvoke(new Action(Frame));
                } catch (InvalidOperationException) {
                    return;  // La ventana ya se ha cerrado
                }
            }
        }

        private void Frame() {
            Volatile.Write(ref pending, 0);
            if (running) frame();
        }
    }
}
