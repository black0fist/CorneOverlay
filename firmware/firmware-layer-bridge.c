/* Optional integration for the keyboard's Vial/QMK keymap source.
 * NOT an independently flashable firmware file. No firmware has been changed.
 * Merge into an existing raw_hid_receive_kb() if the keyboard defines one.
 * Query: C7 4F 56 4C. Response: signature, version 1, active mask LE32,
 * default mask LE32. VIA sends the response after this callback returns.
 */
#include QMK_KEYBOARD_H
#include "vial.h"
#include <string.h>

void raw_hid_receive_kb(uint8_t *data, uint8_t length) {
    if (length == 32 && data[0] == 0xC7 && data[1] == 'O' && data[2] == 'V' && data[3] == 'L' && vial_unlocked) {
        uint32_t active = (uint32_t)layer_state;
        uint32_t base = (uint32_t)default_layer_state;
        memset(data + 4, 0, length - 4);
        data[4] = 1;
        for (uint8_t i = 0; i < 4; ++i) {
            data[5 + i] = (active >> (8 * i)) & 0xFF;
            data[9 + i] = (base >> (8 * i)) & 0xFF;
        }
    } else {
        data[0] = 0xFF;
    }
}
