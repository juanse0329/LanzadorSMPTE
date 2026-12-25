# CueLine para tablet
App Android que mostrará y controlará CueLine. Hoy solo existe el **modo demo**: sin servidor y sin tocar el programa de Windows.

- `nucleo/`: datos, pedidos, reglas del reloj y un computador de mentira (`ServidorDemo`). No depende de Android ni usa la red.
- Las pantallas se harán cuando el Product Owner elija la línea gráfica.

Las pantallas solo conocerán la interfaz `Servidor`. Después de la 1.0 se agrega el que habla por la red, sin rehacerlas.

Pruebas: `gradle -p android :nucleo:test`
