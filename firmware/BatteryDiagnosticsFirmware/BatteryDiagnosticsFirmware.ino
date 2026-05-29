
#include <Wire.h>


const int PWM_PIN = 9;                 
const float R_SHUNT_OHM = 0.10f;       

static const uint8_t REG_SHUNT_V = 0x01;
static const uint8_t REG_BUS_V   = 0x02;


static const float SHUNT_LSB_V = 2.5e-6f;   
static const float BUS_LSB_V   = 1.25e-3f;  


uint8_t g_addr = 0;
int g_pwm = 0;
bool g_stop = false;

static inline float absf(float x){ return x < 0 ? -x : x; }

bool i2cPing(uint8_t addr) {
  Wire.beginTransmission(addr);
  return (Wire.endTransmission() == 0);
}

uint8_t findInaAddr() {
  for (uint8_t a = 0x40; a <= 0x4F; a++) {
    if (i2cPing(a)) return a;
  }
  return 0;
}

uint16_t readReg16(uint8_t reg) {
  Wire.beginTransmission(g_addr);
  Wire.write(reg);
  Wire.endTransmission(false);
  Wire.requestFrom(g_addr, (uint8_t)2);
  uint16_t hi = Wire.read();
  uint16_t lo = Wire.read();
  return (hi << 8) | lo;
}

void setPWM(int pwm) {
  if (pwm < 0) pwm = 0;
  if (pwm > 255) pwm = 255;
  g_pwm = pwm;
  analogWrite(PWM_PIN, g_pwm);
}

void readVI(float &v_bus, float &i_amp) {
  int16_t rawShunt = (int16_t)readReg16(REG_SHUNT_V); 
  uint16_t rawBus  = readReg16(REG_BUS_V);            

  float vShunt = (float)rawShunt * SHUNT_LSB_V;
  v_bus = (float)rawBus * BUS_LSB_V;
  i_amp = vShunt / R_SHUNT_OHM;
}

void readVI_avg(int n, float &v_bus, float &i_amp) {
  float vs = 0, is = 0;
  for (int k = 0; k < n; k++) {
    float v, i;
    readVI(v, i);
    vs += v;
    is += i;
    delay(5);
  }
  v_bus = vs / n;
  i_amp = is / n;
}


void regulateCurrent_mA(float target_mA) {
  if (target_mA <= 1.0f) { setPWM(0); return; }

  float v, i;
  readVI_avg(4, v, i);

  float targetA = target_mA / 1000.0f;
  float errA = targetA - i;      
  float aerr = absf(errA);

  int step = 1;
  if (aerr > 0.30f) step = 12;
  else if (aerr > 0.15f) step = 6;
  else if (aerr > 0.05f) step = 2;

  if (errA > 0) setPWM(g_pwm + step);
  else         setPWM(g_pwm - step);
}


void handleSerialNonBlocking() {
  if (!Serial.available()) return;
  String line = Serial.readStringUntil('\n');
  line.trim();
  if (line.length() == 0) return;

  String up = line;
  up.toUpperCase();

  if (up == "STOP") {
    g_stop = true;
    setPWM(0);
    Serial.println("OK;MODE=STOP");
    return;
  }

  if (up.startsWith("PWM")) {
    int sp = up.indexOf(' ');
    int val = (sp > 0) ? up.substring(sp + 1).toInt() : 0;
    g_stop = false;
    setPWM(val);
    Serial.print("OK;MODE=PWM;PWM=");
    Serial.println(g_pwm);
    return;
  }

  
  if (up.startsWith("STEP")) {
    int sp1 = line.indexOf(' ');
    int sp2 = (sp1 > 0) ? line.indexOf(' ', sp1 + 1) : -1;
    if (sp1 < 0 || sp2 < 0) {
      Serial.println("ERR;Use: STEP <mA> <seconds>");
      return;
    }
    float mA = line.substring(sp1 + 1, sp2).toFloat();
    int sec = line.substring(sp2 + 1).toInt();
    if (sec <= 0) sec = 1;

    g_stop = false;
    runStep(mA, sec);
    return;
  }

  
  if (up.startsWith("CAP")) {
    String s = line; s.replace(',', '.');

    int p1 = s.indexOf(' ');
    int p2 = (p1>0)? s.indexOf(' ', p1+1) : -1;
    int p3 = (p2>0)? s.indexOf(' ', p2+1) : -1;
    int p4 = (p3>0)? s.indexOf(' ', p3+1) : -1;
    if (p1<0 || p2<0 || p3<0 || p4<0) {
      Serial.println("ERR;Use: CAP <mA> <Vstart> <Vstep> <Vend>");
      return;
    }

    float mA = s.substring(p1+1, p2).toFloat();
    float vStart = s.substring(p2+1, p3).toFloat();
    float vStep  = s.substring(p3+1, p4).toFloat();
    float vEnd   = s.substring(p4+1).toFloat();

    if (vStep <= 0) vStep = 0.05f;

    g_stop = false;
    runCapacity(mA, vStart, vStep, vEnd);
    return;
  }

  Serial.println("Commands: STEP <mA> <sec>, CAP <mA> <Vstart> <Vstep> <Vend>, PWM <0..255>, STOP");
}


void logLine(const char* mode, unsigned long t_ms, float it_mA, float v, float i, float extra = NAN) {
  Serial.print("MODE="); Serial.print(mode);
  Serial.print(";T=");   Serial.print(t_ms);
  Serial.print(";ITmA=");Serial.print(it_mA, 0);
  Serial.print(";V=");   Serial.print(v, 3);
  Serial.print(";I=");   Serial.print(i, 3);
  Serial.print(";PWM="); Serial.print(g_pwm);
  if (!isnan(extra)) {
    Serial.print(";TH="); Serial.print(extra, 3);
  }
  Serial.println();
}

void runStep(float target_mA, int waitSec) {
  unsigned long t0 = millis();

  for (int k = 0; k < 20 && !g_stop; k++) {
    regulateCurrent_mA(target_mA);
    handleSerialNonBlocking();
    delay(50);
  }

  unsigned long endAt = millis() + (unsigned long)waitSec * 1000UL;
  while (!g_stop && millis() < endAt) {
    regulateCurrent_mA(target_mA);
    handleSerialNonBlocking();
    delay(50);
  }

  float v, i;
  readVI_avg(10, v, i);
  logLine("STEP", millis() - t0, target_mA, v, i);

  setPWM(0);
}

void runCapacity(float target_mA, float vStart, float vStep, float vEnd) {
  unsigned long t0 = millis();

  float nextTh = vStart; 
  if (vStep <= 0) vStep = 0.05f;

  while (!g_stop) {
    regulateCurrent_mA(target_mA);
    handleSerialNonBlocking();

    float v, i;
    readVI_avg(6, v, i);

    if (v <= vStart + 0.005f) break; 
    delay(100);
  }

  while (!g_stop) {
    regulateCurrent_mA(target_mA);
    handleSerialNonBlocking();

    float v, i;
    readVI_avg(8, v, i);

    if (v <= nextTh + 0.0005f) {
      logLine("CAP", millis() - t0, target_mA, v, i, nextTh);
      nextTh -= vStep;
    }

    if (v <= vEnd) {
      logLine("CAP_END", millis() - t0, target_mA, v, i);
      break;
    }

    delay(100);
  }

  setPWM(0);
}
void setup() {
  Serial.begin(9600);
  Wire.begin();

  pinMode(PWM_PIN, OUTPUT);
  setPWM(0);

  g_addr = findInaAddr();
  if (!g_addr) {
    Serial.println("ERR;INA226 not found (0x40..0x4F). Check VCC/GND/SDA/SCL.");
  } else {
    Serial.print("OK;INA226=0x");
    Serial.println(g_addr, HEX);
    Serial.println("Commands: STEP <mA> <sec>, CAP <mA> <Vstart> <Vstep> <Vend>, PWM <0..255>, STOP");
  }
}

void loop() {
  handleSerialNonBlocking();
  static unsigned long tLast = 0;
  if (millis() - tLast >= 800) {
    tLast = millis();
    float v, i;
    if (g_addr) {
      readVI_avg(6, v, i);
      logLine("LIVE", 0, 0, v, i);
    }
  }
}