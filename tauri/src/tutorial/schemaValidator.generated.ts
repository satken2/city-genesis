// @ts-nocheck
// tools/tutorial/generate-schema-validator.mjs が schema.json から生成する。編集しない(npm run gen:tutorial-validator)。
export const validate = validate10;
export default validate10;
const schema11 = {"type":"object","properties":{"version":{"const":1},"id":{"type":"string","minLength":1},"setup":{"type":"array","items":{"oneOf":[{"type":"object","properties":{"type":{"const":"create"},"resource":{"enum":["paths","parcels","zones","buildings"]},"bind":{"type":"string","minLength":1},"body":{"type":"object","additionalProperties":{"$ref":"#/definitions/value"}}},"required":["type","resource","bind","body"],"additionalProperties":false},{"type":"object","properties":{"type":{"const":"completeConstruction"},"target":{"type":"string","minLength":1}},"required":["type","target"],"additionalProperties":false},{"type":"object","properties":{"type":{"const":"reload"}},"required":["type"],"additionalProperties":false},{"type":"object","properties":{"type":{"const":"scenarioAction"},"scenario":{"enum":["controls"]},"action":{"type":"string","minLength":1}},"required":["type","scenario","action"],"additionalProperties":false}]}},"steps":{"type":"array","items":{"type":"object","properties":{"id":{"type":"string","minLength":1},"legacyStep":{"type":"integer","minimum":1},"phases":{"type":"array","items":{"type":"object","properties":{"id":{"type":"string","minLength":1},"textKey":{"type":"string","minLength":1},"ui":{"type":"object","properties":{"policy":{"enum":["highlight","related","strict"]},"hideLayer":{"const":"alert"},"allow":{"type":"array","items":{"type":"string","minLength":1}},"highlight":{"type":"array","items":{"type":"string","minLength":1}}},"required":["policy","allow","highlight"],"additionalProperties":false},"world":{"type":"object","properties":{"mode":{"enum":["observe","blocked","path"]},"markers":{"type":"array","items":{"type":"array","items":{"type":"number"},"minItems":3,"maxItems":3}},"path":{"type":"object","properties":{"points":{"type":"array","items":{"type":"array","items":{"type":"number"},"minItems":3,"maxItems":3},"minItems":2,"maxItems":2},"radius":{"type":"number","exclusiveMinimum":0},"variant":{"$ref":"#/definitions/value"},"auto":{"const":true},"bind":{"type":"string","minLength":1}},"required":["points","radius","variant"],"additionalProperties":false},"building":{"type":"object","properties":{"point":{"type":"array","items":{"type":"number"},"minItems":3,"maxItems":3},"radius":{"type":"number","exclusiveMinimum":0},"variant":{"$ref":"#/definitions/value"}},"required":["point","radius","variant"],"additionalProperties":false},"camera":{"type":"object","properties":{"target":{"type":"array","items":{"type":"number"},"minItems":3,"maxItems":3},"distance":{"type":"number","exclusiveMinimum":0},"yaw":{"type":"number"},"pitch":{"type":"number","minimum":5,"maximum":89},"lookUp":{"type":"boolean"},"accidentPath":{"type":"object","properties":{"$ref":{"type":"string","minLength":1}},"required":["$ref"],"additionalProperties":false}},"required":["target","distance","yaw","pitch"],"additionalProperties":false},"night":{"type":"boolean"}},"required":["mode"],"additionalProperties":false},"until":{"$ref":"#/definitions/condition"}},"required":["id","textKey","ui","world","until"],"additionalProperties":false},"minItems":1},"beforeCheck":{"type":"array","items":{"oneOf":[{"type":"object","properties":{"type":{"const":"create"},"resource":{"enum":["paths","parcels","zones","buildings"]},"bind":{"type":"string","minLength":1},"body":{"type":"object","additionalProperties":{"$ref":"#/definitions/value"}}},"required":["type","resource","bind","body"],"additionalProperties":false},{"type":"object","properties":{"type":{"const":"completeConstruction"},"target":{"type":"string","minLength":1}},"required":["type","target"],"additionalProperties":false},{"type":"object","properties":{"type":{"const":"reload"}},"required":["type"],"additionalProperties":false},{"type":"object","properties":{"type":{"const":"scenarioAction"},"scenario":{"enum":["controls"]},"action":{"type":"string","minLength":1}},"required":["type","scenario","action"],"additionalProperties":false}]}},"complete":{"$ref":"#/definitions/condition"},"afterCheck":{"type":"array","items":{"oneOf":[{"type":"object","properties":{"type":{"const":"create"},"resource":{"enum":["paths","parcels","zones","buildings"]},"bind":{"type":"string","minLength":1},"body":{"type":"object","additionalProperties":{"$ref":"#/definitions/value"}}},"required":["type","resource","bind","body"],"additionalProperties":false},{"type":"object","properties":{"type":{"const":"completeConstruction"},"target":{"type":"string","minLength":1}},"required":["type","target"],"additionalProperties":false},{"type":"object","properties":{"type":{"const":"reload"}},"required":["type"],"additionalProperties":false},{"type":"object","properties":{"type":{"const":"scenarioAction"},"scenario":{"enum":["controls"]},"action":{"type":"string","minLength":1}},"required":["type","scenario","action"],"additionalProperties":false}]}}},"required":["id","legacyStep","phases"],"additionalProperties":false}}},"required":["version","id","steps"],"additionalProperties":false,"$schema":"http://json-schema.org/draft-07/schema#","definitions":{"value":{"anyOf":[{"type":["null","boolean","number","string"]},{"type":"array","items":{"$ref":"#/definitions/value"}},{"type":"object","additionalProperties":{"$ref":"#/definitions/value"}}]},"match":{"type":"object","properties":{"field":{"type":"string","minLength":1},"equals":{"$ref":"#/definitions/value"},"notEquals":{"$ref":"#/definitions/value"},"oneOf":{"type":"array","items":{"$ref":"#/definitions/value"},"minItems":1},"greaterThan":{"type":"number"}},"required":["field"],"additionalProperties":false,"oneOf":[{"required":["equals"]},{"required":["notEquals"]},{"required":["oneOf"]},{"required":["greaterThan"]}]},"condition":{"oneOf":[{"type":"object","properties":{"type":{"const":"ack"}},"required":["type"],"additionalProperties":false},{"type":"object","properties":{"type":{"enum":["all","any"]},"conditions":{"type":"array","items":{"$ref":"#/definitions/condition"},"minItems":1}},"required":["type","conditions"],"additionalProperties":false},{"type":"object","properties":{"type":{"const":"page"},"id":{"type":"string","minLength":1}},"required":["type","id"],"additionalProperties":false},{"type":"object","properties":{"type":{"const":"window"},"window":{"type":"string","minLength":1},"target":{"type":"string","minLength":1}},"required":["type","window"],"additionalProperties":false},{"type":"object","properties":{"type":{"const":"pathVariant"},"value":{"$ref":"#/definitions/value"}},"required":["type","value"],"additionalProperties":false},{"type":"object","properties":{"type":{"const":"pathPoints"},"count":{"type":"integer","minimum":0},"phase":{"enum":["placing","editing","inactive"]}},"required":["type","count"],"additionalProperties":false},{"type":"object","properties":{"type":{"const":"homeVisit"},"target":{"type":"string","minLength":1},"powered":{"type":"boolean"}},"required":["type","target","powered"],"additionalProperties":false},{"type":"object","properties":{"type":{"const":"hudMode"},"mode":{"enum":["bulldozer"]}},"required":["type","mode"],"additionalProperties":false},{"type":"object","properties":{"type":{"const":"entity"},"resource":{"enum":["paths","parcels","buildings","agents","zones","city","budgets","lines","tutorial"]},"where":{"type":"array","items":{"$ref":"#/definitions/match"}},"bind":{"type":"string","minLength":1},"target":{"type":"string","minLength":1}},"required":["type","resource","where"],"additionalProperties":false},{"type":"object","properties":{"type":{"const":"budgetRatio"},"category":{"type":"string","minLength":1},"min":{"type":"number","minimum":0,"maximum":1}},"required":["type","category","min"],"additionalProperties":false},{"type":"object","properties":{"type":{"const":"connected"},"from":{"type":"string","minLength":1},"to":{"type":"string","minLength":1},"terminal":{"type":"string","minLength":1},"where":{"type":"array","items":{"$ref":"#/definitions/match"}}},"required":["type","from","to","terminal","where"],"additionalProperties":false}]},"action":{"oneOf":[{"type":"object","properties":{"type":{"const":"create"},"resource":{"enum":["paths","parcels","zones","buildings"]},"bind":{"type":"string","minLength":1},"body":{"type":"object","additionalProperties":{"$ref":"#/definitions/value"}}},"required":["type","resource","bind","body"],"additionalProperties":false},{"type":"object","properties":{"type":{"const":"completeConstruction"},"target":{"type":"string","minLength":1}},"required":["type","target"],"additionalProperties":false},{"type":"object","properties":{"type":{"const":"reload"}},"required":["type"],"additionalProperties":false},{"type":"object","properties":{"type":{"const":"scenarioAction"},"scenario":{"enum":["controls"]},"action":{"type":"string","minLength":1}},"required":["type","scenario","action"],"additionalProperties":false}]}}};
const func2 = (function ucs2length(str) {
    const len = str.length;
    let length = 0;
    let pos = 0;
    let value;
    while (pos < len) {
        length++;
        value = str.charCodeAt(pos++);
        if (value >= 0xd800 && value <= 0xdbff && pos < len) {
            // high surrogate, and there is a next character
            value = str.charCodeAt(pos);
            if ((value & 0xfc00) === 0xdc00)
                pos++; // low surrogate
        }
    }
    return length;
});
const schema12 = {"anyOf":[{"type":["null","boolean","number","string"]},{"type":"array","items":{"$ref":"#/definitions/value"}},{"type":"object","additionalProperties":{"$ref":"#/definitions/value"}}]};
const wrapper0 = {validate: validate11};

function validate11(data, {instancePath="", parentData, parentDataProperty, rootData=data}={}){
let vErrors = null;
let errors = 0;
const _errs0 = errors;
let valid0 = false;
const _errs1 = errors;
if((((data !== null) && (typeof data !== "boolean")) && (!(typeof data == "number"))) && (typeof data !== "string")){
const err0 = {instancePath,schemaPath:"#/anyOf/0/type",keyword:"type",params:{type: schema12.anyOf[0].type},message:"must be null,boolean,number,string"};
if(vErrors === null){
vErrors = [err0];
}
else {
vErrors.push(err0);
}
errors++;
}
var _valid0 = _errs1 === errors;
valid0 = valid0 || _valid0;
if(!valid0){
const _errs3 = errors;
if(Array.isArray(data)){
const len0 = data.length;
for(let i0=0; i0<len0; i0++){
if(!(wrapper0.validate(data[i0], {instancePath:instancePath+"/" + i0,parentData:data,parentDataProperty:i0,rootData}))){
vErrors = vErrors === null ? wrapper0.validate.errors : vErrors.concat(wrapper0.validate.errors);
errors = vErrors.length;
}
}
}
else {
const err1 = {instancePath,schemaPath:"#/anyOf/1/type",keyword:"type",params:{type: "array"},message:"must be array"};
if(vErrors === null){
vErrors = [err1];
}
else {
vErrors.push(err1);
}
errors++;
}
var _valid0 = _errs3 === errors;
valid0 = valid0 || _valid0;
if(!valid0){
const _errs6 = errors;
if(data && typeof data == "object" && !Array.isArray(data)){
for(const key0 in data){
if(!(wrapper0.validate(data[key0], {instancePath:instancePath+"/" + key0.replace(/~/g, "~0").replace(/\//g, "~1"),parentData:data,parentDataProperty:key0,rootData}))){
vErrors = vErrors === null ? wrapper0.validate.errors : vErrors.concat(wrapper0.validate.errors);
errors = vErrors.length;
}
}
}
else {
const err2 = {instancePath,schemaPath:"#/anyOf/2/type",keyword:"type",params:{type: "object"},message:"must be object"};
if(vErrors === null){
vErrors = [err2];
}
else {
vErrors.push(err2);
}
errors++;
}
var _valid0 = _errs6 === errors;
valid0 = valid0 || _valid0;
}
}
if(!valid0){
const err3 = {instancePath,schemaPath:"#/anyOf",keyword:"anyOf",params:{},message:"must match a schema in anyOf"};
if(vErrors === null){
vErrors = [err3];
}
else {
vErrors.push(err3);
}
errors++;
}
else {
errors = _errs0;
if(vErrors !== null){
if(_errs0){
vErrors.length = _errs0;
}
else {
vErrors = null;
}
}
}
validate11.errors = vErrors;
return errors === 0;
}

const schema13 = {"oneOf":[{"type":"object","properties":{"type":{"const":"ack"}},"required":["type"],"additionalProperties":false},{"type":"object","properties":{"type":{"enum":["all","any"]},"conditions":{"type":"array","items":{"$ref":"#/definitions/condition"},"minItems":1}},"required":["type","conditions"],"additionalProperties":false},{"type":"object","properties":{"type":{"const":"page"},"id":{"type":"string","minLength":1}},"required":["type","id"],"additionalProperties":false},{"type":"object","properties":{"type":{"const":"window"},"window":{"type":"string","minLength":1},"target":{"type":"string","minLength":1}},"required":["type","window"],"additionalProperties":false},{"type":"object","properties":{"type":{"const":"pathVariant"},"value":{"$ref":"#/definitions/value"}},"required":["type","value"],"additionalProperties":false},{"type":"object","properties":{"type":{"const":"pathPoints"},"count":{"type":"integer","minimum":0},"phase":{"enum":["placing","editing","inactive"]}},"required":["type","count"],"additionalProperties":false},{"type":"object","properties":{"type":{"const":"homeVisit"},"target":{"type":"string","minLength":1},"powered":{"type":"boolean"}},"required":["type","target","powered"],"additionalProperties":false},{"type":"object","properties":{"type":{"const":"hudMode"},"mode":{"enum":["bulldozer"]}},"required":["type","mode"],"additionalProperties":false},{"type":"object","properties":{"type":{"const":"entity"},"resource":{"enum":["paths","parcels","buildings","agents","zones","city","budgets","lines","tutorial"]},"where":{"type":"array","items":{"$ref":"#/definitions/match"}},"bind":{"type":"string","minLength":1},"target":{"type":"string","minLength":1}},"required":["type","resource","where"],"additionalProperties":false},{"type":"object","properties":{"type":{"const":"budgetRatio"},"category":{"type":"string","minLength":1},"min":{"type":"number","minimum":0,"maximum":1}},"required":["type","category","min"],"additionalProperties":false},{"type":"object","properties":{"type":{"const":"connected"},"from":{"type":"string","minLength":1},"to":{"type":"string","minLength":1},"terminal":{"type":"string","minLength":1},"where":{"type":"array","items":{"$ref":"#/definitions/match"}}},"required":["type","from","to","terminal","where"],"additionalProperties":false}]};
const wrapper2 = {validate: validate15};
const schema14 = {"type":"object","properties":{"field":{"type":"string","minLength":1},"equals":{"$ref":"#/definitions/value"},"notEquals":{"$ref":"#/definitions/value"},"oneOf":{"type":"array","items":{"$ref":"#/definitions/value"},"minItems":1},"greaterThan":{"type":"number"}},"required":["field"],"additionalProperties":false,"oneOf":[{"required":["equals"]},{"required":["notEquals"]},{"required":["oneOf"]},{"required":["greaterThan"]}]};

function validate17(data, {instancePath="", parentData, parentDataProperty, rootData=data}={}){
let vErrors = null;
let errors = 0;
const _errs1 = errors;
let valid0 = false;
let passing0 = null;
const _errs2 = errors;
if(data && typeof data == "object" && !Array.isArray(data)){
if(data.equals === undefined){
const err0 = {instancePath,schemaPath:"#/oneOf/0/required",keyword:"required",params:{missingProperty: "equals"},message:"must have required property '"+"equals"+"'"};
if(vErrors === null){
vErrors = [err0];
}
else {
vErrors.push(err0);
}
errors++;
}
}
var _valid0 = _errs2 === errors;
if(_valid0){
valid0 = true;
passing0 = 0;
}
const _errs3 = errors;
if(data && typeof data == "object" && !Array.isArray(data)){
if(data.notEquals === undefined){
const err1 = {instancePath,schemaPath:"#/oneOf/1/required",keyword:"required",params:{missingProperty: "notEquals"},message:"must have required property '"+"notEquals"+"'"};
if(vErrors === null){
vErrors = [err1];
}
else {
vErrors.push(err1);
}
errors++;
}
}
var _valid0 = _errs3 === errors;
if(_valid0 && valid0){
valid0 = false;
passing0 = [passing0, 1];
}
else {
if(_valid0){
valid0 = true;
passing0 = 1;
}
const _errs4 = errors;
if(data && typeof data == "object" && !Array.isArray(data)){
if(data.oneOf === undefined){
const err2 = {instancePath,schemaPath:"#/oneOf/2/required",keyword:"required",params:{missingProperty: "oneOf"},message:"must have required property '"+"oneOf"+"'"};
if(vErrors === null){
vErrors = [err2];
}
else {
vErrors.push(err2);
}
errors++;
}
}
var _valid0 = _errs4 === errors;
if(_valid0 && valid0){
valid0 = false;
passing0 = [passing0, 2];
}
else {
if(_valid0){
valid0 = true;
passing0 = 2;
}
const _errs5 = errors;
if(data && typeof data == "object" && !Array.isArray(data)){
if(data.greaterThan === undefined){
const err3 = {instancePath,schemaPath:"#/oneOf/3/required",keyword:"required",params:{missingProperty: "greaterThan"},message:"must have required property '"+"greaterThan"+"'"};
if(vErrors === null){
vErrors = [err3];
}
else {
vErrors.push(err3);
}
errors++;
}
}
var _valid0 = _errs5 === errors;
if(_valid0 && valid0){
valid0 = false;
passing0 = [passing0, 3];
}
else {
if(_valid0){
valid0 = true;
passing0 = 3;
}
}
}
}
if(!valid0){
const err4 = {instancePath,schemaPath:"#/oneOf",keyword:"oneOf",params:{passingSchemas: passing0},message:"must match exactly one schema in oneOf"};
if(vErrors === null){
vErrors = [err4];
}
else {
vErrors.push(err4);
}
errors++;
}
else {
errors = _errs1;
if(vErrors !== null){
if(_errs1){
vErrors.length = _errs1;
}
else {
vErrors = null;
}
}
}
if(data && typeof data == "object" && !Array.isArray(data)){
if(data.field === undefined){
const err5 = {instancePath,schemaPath:"#/required",keyword:"required",params:{missingProperty: "field"},message:"must have required property '"+"field"+"'"};
if(vErrors === null){
vErrors = [err5];
}
else {
vErrors.push(err5);
}
errors++;
}
for(const key0 in data){
if(!(((((key0 === "field") || (key0 === "equals")) || (key0 === "notEquals")) || (key0 === "oneOf")) || (key0 === "greaterThan"))){
const err6 = {instancePath,schemaPath:"#/additionalProperties",keyword:"additionalProperties",params:{additionalProperty: key0},message:"must NOT have additional properties"};
if(vErrors === null){
vErrors = [err6];
}
else {
vErrors.push(err6);
}
errors++;
}
}
if(data.field !== undefined){
let data0 = data.field;
if(typeof data0 === "string"){
if(func2(data0) < 1){
const err7 = {instancePath:instancePath+"/field",schemaPath:"#/properties/field/minLength",keyword:"minLength",params:{limit: 1},message:"must NOT have fewer than 1 characters"};
if(vErrors === null){
vErrors = [err7];
}
else {
vErrors.push(err7);
}
errors++;
}
}
else {
const err8 = {instancePath:instancePath+"/field",schemaPath:"#/properties/field/type",keyword:"type",params:{type: "string"},message:"must be string"};
if(vErrors === null){
vErrors = [err8];
}
else {
vErrors.push(err8);
}
errors++;
}
}
if(data.equals !== undefined){
if(!(validate11(data.equals, {instancePath:instancePath+"/equals",parentData:data,parentDataProperty:"equals",rootData}))){
vErrors = vErrors === null ? validate11.errors : vErrors.concat(validate11.errors);
errors = vErrors.length;
}
}
if(data.notEquals !== undefined){
if(!(validate11(data.notEquals, {instancePath:instancePath+"/notEquals",parentData:data,parentDataProperty:"notEquals",rootData}))){
vErrors = vErrors === null ? validate11.errors : vErrors.concat(validate11.errors);
errors = vErrors.length;
}
}
if(data.oneOf !== undefined){
let data3 = data.oneOf;
if(Array.isArray(data3)){
if(data3.length < 1){
const err9 = {instancePath:instancePath+"/oneOf",schemaPath:"#/properties/oneOf/minItems",keyword:"minItems",params:{limit: 1},message:"must NOT have fewer than 1 items"};
if(vErrors === null){
vErrors = [err9];
}
else {
vErrors.push(err9);
}
errors++;
}
const len0 = data3.length;
for(let i0=0; i0<len0; i0++){
if(!(validate11(data3[i0], {instancePath:instancePath+"/oneOf/" + i0,parentData:data3,parentDataProperty:i0,rootData}))){
vErrors = vErrors === null ? validate11.errors : vErrors.concat(validate11.errors);
errors = vErrors.length;
}
}
}
else {
const err10 = {instancePath:instancePath+"/oneOf",schemaPath:"#/properties/oneOf/type",keyword:"type",params:{type: "array"},message:"must be array"};
if(vErrors === null){
vErrors = [err10];
}
else {
vErrors.push(err10);
}
errors++;
}
}
if(data.greaterThan !== undefined){
if(!(typeof data.greaterThan == "number")){
const err11 = {instancePath:instancePath+"/greaterThan",schemaPath:"#/properties/greaterThan/type",keyword:"type",params:{type: "number"},message:"must be number"};
if(vErrors === null){
vErrors = [err11];
}
else {
vErrors.push(err11);
}
errors++;
}
}
}
else {
const err12 = {instancePath,schemaPath:"#/type",keyword:"type",params:{type: "object"},message:"must be object"};
if(vErrors === null){
vErrors = [err12];
}
else {
vErrors.push(err12);
}
errors++;
}
validate17.errors = vErrors;
return errors === 0;
}


function validate15(data, {instancePath="", parentData, parentDataProperty, rootData=data}={}){
let vErrors = null;
let errors = 0;
const _errs0 = errors;
let valid0 = false;
let passing0 = null;
const _errs1 = errors;
if(data && typeof data == "object" && !Array.isArray(data)){
if(data.type === undefined){
const err0 = {instancePath,schemaPath:"#/oneOf/0/required",keyword:"required",params:{missingProperty: "type"},message:"must have required property '"+"type"+"'"};
if(vErrors === null){
vErrors = [err0];
}
else {
vErrors.push(err0);
}
errors++;
}
for(const key0 in data){
if(!(key0 === "type")){
const err1 = {instancePath,schemaPath:"#/oneOf/0/additionalProperties",keyword:"additionalProperties",params:{additionalProperty: key0},message:"must NOT have additional properties"};
if(vErrors === null){
vErrors = [err1];
}
else {
vErrors.push(err1);
}
errors++;
}
}
if(data.type !== undefined){
if("ack" !== data.type){
const err2 = {instancePath:instancePath+"/type",schemaPath:"#/oneOf/0/properties/type/const",keyword:"const",params:{allowedValue: "ack"},message:"must be equal to constant"};
if(vErrors === null){
vErrors = [err2];
}
else {
vErrors.push(err2);
}
errors++;
}
}
}
else {
const err3 = {instancePath,schemaPath:"#/oneOf/0/type",keyword:"type",params:{type: "object"},message:"must be object"};
if(vErrors === null){
vErrors = [err3];
}
else {
vErrors.push(err3);
}
errors++;
}
var _valid0 = _errs1 === errors;
if(_valid0){
valid0 = true;
passing0 = 0;
}
const _errs5 = errors;
if(data && typeof data == "object" && !Array.isArray(data)){
if(data.type === undefined){
const err4 = {instancePath,schemaPath:"#/oneOf/1/required",keyword:"required",params:{missingProperty: "type"},message:"must have required property '"+"type"+"'"};
if(vErrors === null){
vErrors = [err4];
}
else {
vErrors.push(err4);
}
errors++;
}
if(data.conditions === undefined){
const err5 = {instancePath,schemaPath:"#/oneOf/1/required",keyword:"required",params:{missingProperty: "conditions"},message:"must have required property '"+"conditions"+"'"};
if(vErrors === null){
vErrors = [err5];
}
else {
vErrors.push(err5);
}
errors++;
}
for(const key1 in data){
if(!((key1 === "type") || (key1 === "conditions"))){
const err6 = {instancePath,schemaPath:"#/oneOf/1/additionalProperties",keyword:"additionalProperties",params:{additionalProperty: key1},message:"must NOT have additional properties"};
if(vErrors === null){
vErrors = [err6];
}
else {
vErrors.push(err6);
}
errors++;
}
}
if(data.type !== undefined){
let data1 = data.type;
if(!((data1 === "all") || (data1 === "any"))){
const err7 = {instancePath:instancePath+"/type",schemaPath:"#/oneOf/1/properties/type/enum",keyword:"enum",params:{allowedValues: schema13.oneOf[1].properties.type.enum},message:"must be equal to one of the allowed values"};
if(vErrors === null){
vErrors = [err7];
}
else {
vErrors.push(err7);
}
errors++;
}
}
if(data.conditions !== undefined){
let data2 = data.conditions;
if(Array.isArray(data2)){
if(data2.length < 1){
const err8 = {instancePath:instancePath+"/conditions",schemaPath:"#/oneOf/1/properties/conditions/minItems",keyword:"minItems",params:{limit: 1},message:"must NOT have fewer than 1 items"};
if(vErrors === null){
vErrors = [err8];
}
else {
vErrors.push(err8);
}
errors++;
}
const len0 = data2.length;
for(let i0=0; i0<len0; i0++){
if(!(wrapper2.validate(data2[i0], {instancePath:instancePath+"/conditions/" + i0,parentData:data2,parentDataProperty:i0,rootData}))){
vErrors = vErrors === null ? wrapper2.validate.errors : vErrors.concat(wrapper2.validate.errors);
errors = vErrors.length;
}
}
}
else {
const err9 = {instancePath:instancePath+"/conditions",schemaPath:"#/oneOf/1/properties/conditions/type",keyword:"type",params:{type: "array"},message:"must be array"};
if(vErrors === null){
vErrors = [err9];
}
else {
vErrors.push(err9);
}
errors++;
}
}
}
else {
const err10 = {instancePath,schemaPath:"#/oneOf/1/type",keyword:"type",params:{type: "object"},message:"must be object"};
if(vErrors === null){
vErrors = [err10];
}
else {
vErrors.push(err10);
}
errors++;
}
var _valid0 = _errs5 === errors;
if(_valid0 && valid0){
valid0 = false;
passing0 = [passing0, 1];
}
else {
if(_valid0){
valid0 = true;
passing0 = 1;
}
const _errs12 = errors;
if(data && typeof data == "object" && !Array.isArray(data)){
if(data.type === undefined){
const err11 = {instancePath,schemaPath:"#/oneOf/2/required",keyword:"required",params:{missingProperty: "type"},message:"must have required property '"+"type"+"'"};
if(vErrors === null){
vErrors = [err11];
}
else {
vErrors.push(err11);
}
errors++;
}
if(data.id === undefined){
const err12 = {instancePath,schemaPath:"#/oneOf/2/required",keyword:"required",params:{missingProperty: "id"},message:"must have required property '"+"id"+"'"};
if(vErrors === null){
vErrors = [err12];
}
else {
vErrors.push(err12);
}
errors++;
}
for(const key2 in data){
if(!((key2 === "type") || (key2 === "id"))){
const err13 = {instancePath,schemaPath:"#/oneOf/2/additionalProperties",keyword:"additionalProperties",params:{additionalProperty: key2},message:"must NOT have additional properties"};
if(vErrors === null){
vErrors = [err13];
}
else {
vErrors.push(err13);
}
errors++;
}
}
if(data.type !== undefined){
if("page" !== data.type){
const err14 = {instancePath:instancePath+"/type",schemaPath:"#/oneOf/2/properties/type/const",keyword:"const",params:{allowedValue: "page"},message:"must be equal to constant"};
if(vErrors === null){
vErrors = [err14];
}
else {
vErrors.push(err14);
}
errors++;
}
}
if(data.id !== undefined){
let data5 = data.id;
if(typeof data5 === "string"){
if(func2(data5) < 1){
const err15 = {instancePath:instancePath+"/id",schemaPath:"#/oneOf/2/properties/id/minLength",keyword:"minLength",params:{limit: 1},message:"must NOT have fewer than 1 characters"};
if(vErrors === null){
vErrors = [err15];
}
else {
vErrors.push(err15);
}
errors++;
}
}
else {
const err16 = {instancePath:instancePath+"/id",schemaPath:"#/oneOf/2/properties/id/type",keyword:"type",params:{type: "string"},message:"must be string"};
if(vErrors === null){
vErrors = [err16];
}
else {
vErrors.push(err16);
}
errors++;
}
}
}
else {
const err17 = {instancePath,schemaPath:"#/oneOf/2/type",keyword:"type",params:{type: "object"},message:"must be object"};
if(vErrors === null){
vErrors = [err17];
}
else {
vErrors.push(err17);
}
errors++;
}
var _valid0 = _errs12 === errors;
if(_valid0 && valid0){
valid0 = false;
passing0 = [passing0, 2];
}
else {
if(_valid0){
valid0 = true;
passing0 = 2;
}
const _errs18 = errors;
if(data && typeof data == "object" && !Array.isArray(data)){
if(data.type === undefined){
const err18 = {instancePath,schemaPath:"#/oneOf/3/required",keyword:"required",params:{missingProperty: "type"},message:"must have required property '"+"type"+"'"};
if(vErrors === null){
vErrors = [err18];
}
else {
vErrors.push(err18);
}
errors++;
}
if(data.window === undefined){
const err19 = {instancePath,schemaPath:"#/oneOf/3/required",keyword:"required",params:{missingProperty: "window"},message:"must have required property '"+"window"+"'"};
if(vErrors === null){
vErrors = [err19];
}
else {
vErrors.push(err19);
}
errors++;
}
for(const key3 in data){
if(!(((key3 === "type") || (key3 === "window")) || (key3 === "target"))){
const err20 = {instancePath,schemaPath:"#/oneOf/3/additionalProperties",keyword:"additionalProperties",params:{additionalProperty: key3},message:"must NOT have additional properties"};
if(vErrors === null){
vErrors = [err20];
}
else {
vErrors.push(err20);
}
errors++;
}
}
if(data.type !== undefined){
if("window" !== data.type){
const err21 = {instancePath:instancePath+"/type",schemaPath:"#/oneOf/3/properties/type/const",keyword:"const",params:{allowedValue: "window"},message:"must be equal to constant"};
if(vErrors === null){
vErrors = [err21];
}
else {
vErrors.push(err21);
}
errors++;
}
}
if(data.window !== undefined){
let data7 = data.window;
if(typeof data7 === "string"){
if(func2(data7) < 1){
const err22 = {instancePath:instancePath+"/window",schemaPath:"#/oneOf/3/properties/window/minLength",keyword:"minLength",params:{limit: 1},message:"must NOT have fewer than 1 characters"};
if(vErrors === null){
vErrors = [err22];
}
else {
vErrors.push(err22);
}
errors++;
}
}
else {
const err23 = {instancePath:instancePath+"/window",schemaPath:"#/oneOf/3/properties/window/type",keyword:"type",params:{type: "string"},message:"must be string"};
if(vErrors === null){
vErrors = [err23];
}
else {
vErrors.push(err23);
}
errors++;
}
}
if(data.target !== undefined){
let data8 = data.target;
if(typeof data8 === "string"){
if(func2(data8) < 1){
const err24 = {instancePath:instancePath+"/target",schemaPath:"#/oneOf/3/properties/target/minLength",keyword:"minLength",params:{limit: 1},message:"must NOT have fewer than 1 characters"};
if(vErrors === null){
vErrors = [err24];
}
else {
vErrors.push(err24);
}
errors++;
}
}
else {
const err25 = {instancePath:instancePath+"/target",schemaPath:"#/oneOf/3/properties/target/type",keyword:"type",params:{type: "string"},message:"must be string"};
if(vErrors === null){
vErrors = [err25];
}
else {
vErrors.push(err25);
}
errors++;
}
}
}
else {
const err26 = {instancePath,schemaPath:"#/oneOf/3/type",keyword:"type",params:{type: "object"},message:"must be object"};
if(vErrors === null){
vErrors = [err26];
}
else {
vErrors.push(err26);
}
errors++;
}
var _valid0 = _errs18 === errors;
if(_valid0 && valid0){
valid0 = false;
passing0 = [passing0, 3];
}
else {
if(_valid0){
valid0 = true;
passing0 = 3;
}
const _errs26 = errors;
if(data && typeof data == "object" && !Array.isArray(data)){
if(data.type === undefined){
const err27 = {instancePath,schemaPath:"#/oneOf/4/required",keyword:"required",params:{missingProperty: "type"},message:"must have required property '"+"type"+"'"};
if(vErrors === null){
vErrors = [err27];
}
else {
vErrors.push(err27);
}
errors++;
}
if(data.value === undefined){
const err28 = {instancePath,schemaPath:"#/oneOf/4/required",keyword:"required",params:{missingProperty: "value"},message:"must have required property '"+"value"+"'"};
if(vErrors === null){
vErrors = [err28];
}
else {
vErrors.push(err28);
}
errors++;
}
for(const key4 in data){
if(!((key4 === "type") || (key4 === "value"))){
const err29 = {instancePath,schemaPath:"#/oneOf/4/additionalProperties",keyword:"additionalProperties",params:{additionalProperty: key4},message:"must NOT have additional properties"};
if(vErrors === null){
vErrors = [err29];
}
else {
vErrors.push(err29);
}
errors++;
}
}
if(data.type !== undefined){
if("pathVariant" !== data.type){
const err30 = {instancePath:instancePath+"/type",schemaPath:"#/oneOf/4/properties/type/const",keyword:"const",params:{allowedValue: "pathVariant"},message:"must be equal to constant"};
if(vErrors === null){
vErrors = [err30];
}
else {
vErrors.push(err30);
}
errors++;
}
}
if(data.value !== undefined){
if(!(validate11(data.value, {instancePath:instancePath+"/value",parentData:data,parentDataProperty:"value",rootData}))){
vErrors = vErrors === null ? validate11.errors : vErrors.concat(validate11.errors);
errors = vErrors.length;
}
}
}
else {
const err31 = {instancePath,schemaPath:"#/oneOf/4/type",keyword:"type",params:{type: "object"},message:"must be object"};
if(vErrors === null){
vErrors = [err31];
}
else {
vErrors.push(err31);
}
errors++;
}
var _valid0 = _errs26 === errors;
if(_valid0 && valid0){
valid0 = false;
passing0 = [passing0, 4];
}
else {
if(_valid0){
valid0 = true;
passing0 = 4;
}
const _errs31 = errors;
if(data && typeof data == "object" && !Array.isArray(data)){
if(data.type === undefined){
const err32 = {instancePath,schemaPath:"#/oneOf/5/required",keyword:"required",params:{missingProperty: "type"},message:"must have required property '"+"type"+"'"};
if(vErrors === null){
vErrors = [err32];
}
else {
vErrors.push(err32);
}
errors++;
}
if(data.count === undefined){
const err33 = {instancePath,schemaPath:"#/oneOf/5/required",keyword:"required",params:{missingProperty: "count"},message:"must have required property '"+"count"+"'"};
if(vErrors === null){
vErrors = [err33];
}
else {
vErrors.push(err33);
}
errors++;
}
for(const key5 in data){
if(!(((key5 === "type") || (key5 === "count")) || (key5 === "phase"))){
const err34 = {instancePath,schemaPath:"#/oneOf/5/additionalProperties",keyword:"additionalProperties",params:{additionalProperty: key5},message:"must NOT have additional properties"};
if(vErrors === null){
vErrors = [err34];
}
else {
vErrors.push(err34);
}
errors++;
}
}
if(data.type !== undefined){
if("pathPoints" !== data.type){
const err35 = {instancePath:instancePath+"/type",schemaPath:"#/oneOf/5/properties/type/const",keyword:"const",params:{allowedValue: "pathPoints"},message:"must be equal to constant"};
if(vErrors === null){
vErrors = [err35];
}
else {
vErrors.push(err35);
}
errors++;
}
}
if(data.count !== undefined){
let data12 = data.count;
if(!((typeof data12 == "number") && (!(data12 % 1) && !isNaN(data12)))){
const err36 = {instancePath:instancePath+"/count",schemaPath:"#/oneOf/5/properties/count/type",keyword:"type",params:{type: "integer"},message:"must be integer"};
if(vErrors === null){
vErrors = [err36];
}
else {
vErrors.push(err36);
}
errors++;
}
if(typeof data12 == "number"){
if(data12 < 0 || isNaN(data12)){
const err37 = {instancePath:instancePath+"/count",schemaPath:"#/oneOf/5/properties/count/minimum",keyword:"minimum",params:{comparison: ">=", limit: 0},message:"must be >= 0"};
if(vErrors === null){
vErrors = [err37];
}
else {
vErrors.push(err37);
}
errors++;
}
}
}
if(data.phase !== undefined){
let data13 = data.phase;
if(!(((data13 === "placing") || (data13 === "editing")) || (data13 === "inactive"))){
const err38 = {instancePath:instancePath+"/phase",schemaPath:"#/oneOf/5/properties/phase/enum",keyword:"enum",params:{allowedValues: schema13.oneOf[5].properties.phase.enum},message:"must be equal to one of the allowed values"};
if(vErrors === null){
vErrors = [err38];
}
else {
vErrors.push(err38);
}
errors++;
}
}
}
else {
const err39 = {instancePath,schemaPath:"#/oneOf/5/type",keyword:"type",params:{type: "object"},message:"must be object"};
if(vErrors === null){
vErrors = [err39];
}
else {
vErrors.push(err39);
}
errors++;
}
var _valid0 = _errs31 === errors;
if(_valid0 && valid0){
valid0 = false;
passing0 = [passing0, 5];
}
else {
if(_valid0){
valid0 = true;
passing0 = 5;
}
const _errs38 = errors;
if(data && typeof data == "object" && !Array.isArray(data)){
if(data.type === undefined){
const err40 = {instancePath,schemaPath:"#/oneOf/6/required",keyword:"required",params:{missingProperty: "type"},message:"must have required property '"+"type"+"'"};
if(vErrors === null){
vErrors = [err40];
}
else {
vErrors.push(err40);
}
errors++;
}
if(data.target === undefined){
const err41 = {instancePath,schemaPath:"#/oneOf/6/required",keyword:"required",params:{missingProperty: "target"},message:"must have required property '"+"target"+"'"};
if(vErrors === null){
vErrors = [err41];
}
else {
vErrors.push(err41);
}
errors++;
}
if(data.powered === undefined){
const err42 = {instancePath,schemaPath:"#/oneOf/6/required",keyword:"required",params:{missingProperty: "powered"},message:"must have required property '"+"powered"+"'"};
if(vErrors === null){
vErrors = [err42];
}
else {
vErrors.push(err42);
}
errors++;
}
for(const key6 in data){
if(!(((key6 === "type") || (key6 === "target")) || (key6 === "powered"))){
const err43 = {instancePath,schemaPath:"#/oneOf/6/additionalProperties",keyword:"additionalProperties",params:{additionalProperty: key6},message:"must NOT have additional properties"};
if(vErrors === null){
vErrors = [err43];
}
else {
vErrors.push(err43);
}
errors++;
}
}
if(data.type !== undefined){
if("homeVisit" !== data.type){
const err44 = {instancePath:instancePath+"/type",schemaPath:"#/oneOf/6/properties/type/const",keyword:"const",params:{allowedValue: "homeVisit"},message:"must be equal to constant"};
if(vErrors === null){
vErrors = [err44];
}
else {
vErrors.push(err44);
}
errors++;
}
}
if(data.target !== undefined){
let data15 = data.target;
if(typeof data15 === "string"){
if(func2(data15) < 1){
const err45 = {instancePath:instancePath+"/target",schemaPath:"#/oneOf/6/properties/target/minLength",keyword:"minLength",params:{limit: 1},message:"must NOT have fewer than 1 characters"};
if(vErrors === null){
vErrors = [err45];
}
else {
vErrors.push(err45);
}
errors++;
}
}
else {
const err46 = {instancePath:instancePath+"/target",schemaPath:"#/oneOf/6/properties/target/type",keyword:"type",params:{type: "string"},message:"must be string"};
if(vErrors === null){
vErrors = [err46];
}
else {
vErrors.push(err46);
}
errors++;
}
}
if(data.powered !== undefined){
if(typeof data.powered !== "boolean"){
const err47 = {instancePath:instancePath+"/powered",schemaPath:"#/oneOf/6/properties/powered/type",keyword:"type",params:{type: "boolean"},message:"must be boolean"};
if(vErrors === null){
vErrors = [err47];
}
else {
vErrors.push(err47);
}
errors++;
}
}
}
else {
const err48 = {instancePath,schemaPath:"#/oneOf/6/type",keyword:"type",params:{type: "object"},message:"must be object"};
if(vErrors === null){
vErrors = [err48];
}
else {
vErrors.push(err48);
}
errors++;
}
var _valid0 = _errs38 === errors;
if(_valid0 && valid0){
valid0 = false;
passing0 = [passing0, 6];
}
else {
if(_valid0){
valid0 = true;
passing0 = 6;
}
const _errs46 = errors;
if(data && typeof data == "object" && !Array.isArray(data)){
if(data.type === undefined){
const err49 = {instancePath,schemaPath:"#/oneOf/7/required",keyword:"required",params:{missingProperty: "type"},message:"must have required property '"+"type"+"'"};
if(vErrors === null){
vErrors = [err49];
}
else {
vErrors.push(err49);
}
errors++;
}
if(data.mode === undefined){
const err50 = {instancePath,schemaPath:"#/oneOf/7/required",keyword:"required",params:{missingProperty: "mode"},message:"must have required property '"+"mode"+"'"};
if(vErrors === null){
vErrors = [err50];
}
else {
vErrors.push(err50);
}
errors++;
}
for(const key7 in data){
if(!((key7 === "type") || (key7 === "mode"))){
const err51 = {instancePath,schemaPath:"#/oneOf/7/additionalProperties",keyword:"additionalProperties",params:{additionalProperty: key7},message:"must NOT have additional properties"};
if(vErrors === null){
vErrors = [err51];
}
else {
vErrors.push(err51);
}
errors++;
}
}
if(data.type !== undefined){
if("hudMode" !== data.type){
const err52 = {instancePath:instancePath+"/type",schemaPath:"#/oneOf/7/properties/type/const",keyword:"const",params:{allowedValue: "hudMode"},message:"must be equal to constant"};
if(vErrors === null){
vErrors = [err52];
}
else {
vErrors.push(err52);
}
errors++;
}
}
if(data.mode !== undefined){
if(!(data.mode === "bulldozer")){
const err53 = {instancePath:instancePath+"/mode",schemaPath:"#/oneOf/7/properties/mode/enum",keyword:"enum",params:{allowedValues: schema13.oneOf[7].properties.mode.enum},message:"must be equal to one of the allowed values"};
if(vErrors === null){
vErrors = [err53];
}
else {
vErrors.push(err53);
}
errors++;
}
}
}
else {
const err54 = {instancePath,schemaPath:"#/oneOf/7/type",keyword:"type",params:{type: "object"},message:"must be object"};
if(vErrors === null){
vErrors = [err54];
}
else {
vErrors.push(err54);
}
errors++;
}
var _valid0 = _errs46 === errors;
if(_valid0 && valid0){
valid0 = false;
passing0 = [passing0, 7];
}
else {
if(_valid0){
valid0 = true;
passing0 = 7;
}
const _errs51 = errors;
if(data && typeof data == "object" && !Array.isArray(data)){
if(data.type === undefined){
const err55 = {instancePath,schemaPath:"#/oneOf/8/required",keyword:"required",params:{missingProperty: "type"},message:"must have required property '"+"type"+"'"};
if(vErrors === null){
vErrors = [err55];
}
else {
vErrors.push(err55);
}
errors++;
}
if(data.resource === undefined){
const err56 = {instancePath,schemaPath:"#/oneOf/8/required",keyword:"required",params:{missingProperty: "resource"},message:"must have required property '"+"resource"+"'"};
if(vErrors === null){
vErrors = [err56];
}
else {
vErrors.push(err56);
}
errors++;
}
if(data.where === undefined){
const err57 = {instancePath,schemaPath:"#/oneOf/8/required",keyword:"required",params:{missingProperty: "where"},message:"must have required property '"+"where"+"'"};
if(vErrors === null){
vErrors = [err57];
}
else {
vErrors.push(err57);
}
errors++;
}
for(const key8 in data){
if(!(((((key8 === "type") || (key8 === "resource")) || (key8 === "where")) || (key8 === "bind")) || (key8 === "target"))){
const err58 = {instancePath,schemaPath:"#/oneOf/8/additionalProperties",keyword:"additionalProperties",params:{additionalProperty: key8},message:"must NOT have additional properties"};
if(vErrors === null){
vErrors = [err58];
}
else {
vErrors.push(err58);
}
errors++;
}
}
if(data.type !== undefined){
if("entity" !== data.type){
const err59 = {instancePath:instancePath+"/type",schemaPath:"#/oneOf/8/properties/type/const",keyword:"const",params:{allowedValue: "entity"},message:"must be equal to constant"};
if(vErrors === null){
vErrors = [err59];
}
else {
vErrors.push(err59);
}
errors++;
}
}
if(data.resource !== undefined){
let data20 = data.resource;
if(!(((((((((data20 === "paths") || (data20 === "parcels")) || (data20 === "buildings")) || (data20 === "agents")) || (data20 === "zones")) || (data20 === "city")) || (data20 === "budgets")) || (data20 === "lines")) || (data20 === "tutorial"))){
const err60 = {instancePath:instancePath+"/resource",schemaPath:"#/oneOf/8/properties/resource/enum",keyword:"enum",params:{allowedValues: schema13.oneOf[8].properties.resource.enum},message:"must be equal to one of the allowed values"};
if(vErrors === null){
vErrors = [err60];
}
else {
vErrors.push(err60);
}
errors++;
}
}
if(data.where !== undefined){
let data21 = data.where;
if(Array.isArray(data21)){
const len1 = data21.length;
for(let i1=0; i1<len1; i1++){
if(!(validate17(data21[i1], {instancePath:instancePath+"/where/" + i1,parentData:data21,parentDataProperty:i1,rootData}))){
vErrors = vErrors === null ? validate17.errors : vErrors.concat(validate17.errors);
errors = vErrors.length;
}
}
}
else {
const err61 = {instancePath:instancePath+"/where",schemaPath:"#/oneOf/8/properties/where/type",keyword:"type",params:{type: "array"},message:"must be array"};
if(vErrors === null){
vErrors = [err61];
}
else {
vErrors.push(err61);
}
errors++;
}
}
if(data.bind !== undefined){
let data23 = data.bind;
if(typeof data23 === "string"){
if(func2(data23) < 1){
const err62 = {instancePath:instancePath+"/bind",schemaPath:"#/oneOf/8/properties/bind/minLength",keyword:"minLength",params:{limit: 1},message:"must NOT have fewer than 1 characters"};
if(vErrors === null){
vErrors = [err62];
}
else {
vErrors.push(err62);
}
errors++;
}
}
else {
const err63 = {instancePath:instancePath+"/bind",schemaPath:"#/oneOf/8/properties/bind/type",keyword:"type",params:{type: "string"},message:"must be string"};
if(vErrors === null){
vErrors = [err63];
}
else {
vErrors.push(err63);
}
errors++;
}
}
if(data.target !== undefined){
let data24 = data.target;
if(typeof data24 === "string"){
if(func2(data24) < 1){
const err64 = {instancePath:instancePath+"/target",schemaPath:"#/oneOf/8/properties/target/minLength",keyword:"minLength",params:{limit: 1},message:"must NOT have fewer than 1 characters"};
if(vErrors === null){
vErrors = [err64];
}
else {
vErrors.push(err64);
}
errors++;
}
}
else {
const err65 = {instancePath:instancePath+"/target",schemaPath:"#/oneOf/8/properties/target/type",keyword:"type",params:{type: "string"},message:"must be string"};
if(vErrors === null){
vErrors = [err65];
}
else {
vErrors.push(err65);
}
errors++;
}
}
}
else {
const err66 = {instancePath,schemaPath:"#/oneOf/8/type",keyword:"type",params:{type: "object"},message:"must be object"};
if(vErrors === null){
vErrors = [err66];
}
else {
vErrors.push(err66);
}
errors++;
}
var _valid0 = _errs51 === errors;
if(_valid0 && valid0){
valid0 = false;
passing0 = [passing0, 8];
}
else {
if(_valid0){
valid0 = true;
passing0 = 8;
}
const _errs63 = errors;
if(data && typeof data == "object" && !Array.isArray(data)){
if(data.type === undefined){
const err67 = {instancePath,schemaPath:"#/oneOf/9/required",keyword:"required",params:{missingProperty: "type"},message:"must have required property '"+"type"+"'"};
if(vErrors === null){
vErrors = [err67];
}
else {
vErrors.push(err67);
}
errors++;
}
if(data.category === undefined){
const err68 = {instancePath,schemaPath:"#/oneOf/9/required",keyword:"required",params:{missingProperty: "category"},message:"must have required property '"+"category"+"'"};
if(vErrors === null){
vErrors = [err68];
}
else {
vErrors.push(err68);
}
errors++;
}
if(data.min === undefined){
const err69 = {instancePath,schemaPath:"#/oneOf/9/required",keyword:"required",params:{missingProperty: "min"},message:"must have required property '"+"min"+"'"};
if(vErrors === null){
vErrors = [err69];
}
else {
vErrors.push(err69);
}
errors++;
}
for(const key9 in data){
if(!(((key9 === "type") || (key9 === "category")) || (key9 === "min"))){
const err70 = {instancePath,schemaPath:"#/oneOf/9/additionalProperties",keyword:"additionalProperties",params:{additionalProperty: key9},message:"must NOT have additional properties"};
if(vErrors === null){
vErrors = [err70];
}
else {
vErrors.push(err70);
}
errors++;
}
}
if(data.type !== undefined){
if("budgetRatio" !== data.type){
const err71 = {instancePath:instancePath+"/type",schemaPath:"#/oneOf/9/properties/type/const",keyword:"const",params:{allowedValue: "budgetRatio"},message:"must be equal to constant"};
if(vErrors === null){
vErrors = [err71];
}
else {
vErrors.push(err71);
}
errors++;
}
}
if(data.category !== undefined){
let data26 = data.category;
if(typeof data26 === "string"){
if(func2(data26) < 1){
const err72 = {instancePath:instancePath+"/category",schemaPath:"#/oneOf/9/properties/category/minLength",keyword:"minLength",params:{limit: 1},message:"must NOT have fewer than 1 characters"};
if(vErrors === null){
vErrors = [err72];
}
else {
vErrors.push(err72);
}
errors++;
}
}
else {
const err73 = {instancePath:instancePath+"/category",schemaPath:"#/oneOf/9/properties/category/type",keyword:"type",params:{type: "string"},message:"must be string"};
if(vErrors === null){
vErrors = [err73];
}
else {
vErrors.push(err73);
}
errors++;
}
}
if(data.min !== undefined){
let data27 = data.min;
if(typeof data27 == "number"){
if(data27 > 1 || isNaN(data27)){
const err74 = {instancePath:instancePath+"/min",schemaPath:"#/oneOf/9/properties/min/maximum",keyword:"maximum",params:{comparison: "<=", limit: 1},message:"must be <= 1"};
if(vErrors === null){
vErrors = [err74];
}
else {
vErrors.push(err74);
}
errors++;
}
if(data27 < 0 || isNaN(data27)){
const err75 = {instancePath:instancePath+"/min",schemaPath:"#/oneOf/9/properties/min/minimum",keyword:"minimum",params:{comparison: ">=", limit: 0},message:"must be >= 0"};
if(vErrors === null){
vErrors = [err75];
}
else {
vErrors.push(err75);
}
errors++;
}
}
else {
const err76 = {instancePath:instancePath+"/min",schemaPath:"#/oneOf/9/properties/min/type",keyword:"type",params:{type: "number"},message:"must be number"};
if(vErrors === null){
vErrors = [err76];
}
else {
vErrors.push(err76);
}
errors++;
}
}
}
else {
const err77 = {instancePath,schemaPath:"#/oneOf/9/type",keyword:"type",params:{type: "object"},message:"must be object"};
if(vErrors === null){
vErrors = [err77];
}
else {
vErrors.push(err77);
}
errors++;
}
var _valid0 = _errs63 === errors;
if(_valid0 && valid0){
valid0 = false;
passing0 = [passing0, 9];
}
else {
if(_valid0){
valid0 = true;
passing0 = 9;
}
const _errs71 = errors;
if(data && typeof data == "object" && !Array.isArray(data)){
if(data.type === undefined){
const err78 = {instancePath,schemaPath:"#/oneOf/10/required",keyword:"required",params:{missingProperty: "type"},message:"must have required property '"+"type"+"'"};
if(vErrors === null){
vErrors = [err78];
}
else {
vErrors.push(err78);
}
errors++;
}
if(data.from === undefined){
const err79 = {instancePath,schemaPath:"#/oneOf/10/required",keyword:"required",params:{missingProperty: "from"},message:"must have required property '"+"from"+"'"};
if(vErrors === null){
vErrors = [err79];
}
else {
vErrors.push(err79);
}
errors++;
}
if(data.to === undefined){
const err80 = {instancePath,schemaPath:"#/oneOf/10/required",keyword:"required",params:{missingProperty: "to"},message:"must have required property '"+"to"+"'"};
if(vErrors === null){
vErrors = [err80];
}
else {
vErrors.push(err80);
}
errors++;
}
if(data.terminal === undefined){
const err81 = {instancePath,schemaPath:"#/oneOf/10/required",keyword:"required",params:{missingProperty: "terminal"},message:"must have required property '"+"terminal"+"'"};
if(vErrors === null){
vErrors = [err81];
}
else {
vErrors.push(err81);
}
errors++;
}
if(data.where === undefined){
const err82 = {instancePath,schemaPath:"#/oneOf/10/required",keyword:"required",params:{missingProperty: "where"},message:"must have required property '"+"where"+"'"};
if(vErrors === null){
vErrors = [err82];
}
else {
vErrors.push(err82);
}
errors++;
}
for(const key10 in data){
if(!(((((key10 === "type") || (key10 === "from")) || (key10 === "to")) || (key10 === "terminal")) || (key10 === "where"))){
const err83 = {instancePath,schemaPath:"#/oneOf/10/additionalProperties",keyword:"additionalProperties",params:{additionalProperty: key10},message:"must NOT have additional properties"};
if(vErrors === null){
vErrors = [err83];
}
else {
vErrors.push(err83);
}
errors++;
}
}
if(data.type !== undefined){
if("connected" !== data.type){
const err84 = {instancePath:instancePath+"/type",schemaPath:"#/oneOf/10/properties/type/const",keyword:"const",params:{allowedValue: "connected"},message:"must be equal to constant"};
if(vErrors === null){
vErrors = [err84];
}
else {
vErrors.push(err84);
}
errors++;
}
}
if(data.from !== undefined){
let data29 = data.from;
if(typeof data29 === "string"){
if(func2(data29) < 1){
const err85 = {instancePath:instancePath+"/from",schemaPath:"#/oneOf/10/properties/from/minLength",keyword:"minLength",params:{limit: 1},message:"must NOT have fewer than 1 characters"};
if(vErrors === null){
vErrors = [err85];
}
else {
vErrors.push(err85);
}
errors++;
}
}
else {
const err86 = {instancePath:instancePath+"/from",schemaPath:"#/oneOf/10/properties/from/type",keyword:"type",params:{type: "string"},message:"must be string"};
if(vErrors === null){
vErrors = [err86];
}
else {
vErrors.push(err86);
}
errors++;
}
}
if(data.to !== undefined){
let data30 = data.to;
if(typeof data30 === "string"){
if(func2(data30) < 1){
const err87 = {instancePath:instancePath+"/to",schemaPath:"#/oneOf/10/properties/to/minLength",keyword:"minLength",params:{limit: 1},message:"must NOT have fewer than 1 characters"};
if(vErrors === null){
vErrors = [err87];
}
else {
vErrors.push(err87);
}
errors++;
}
}
else {
const err88 = {instancePath:instancePath+"/to",schemaPath:"#/oneOf/10/properties/to/type",keyword:"type",params:{type: "string"},message:"must be string"};
if(vErrors === null){
vErrors = [err88];
}
else {
vErrors.push(err88);
}
errors++;
}
}
if(data.terminal !== undefined){
let data31 = data.terminal;
if(typeof data31 === "string"){
if(func2(data31) < 1){
const err89 = {instancePath:instancePath+"/terminal",schemaPath:"#/oneOf/10/properties/terminal/minLength",keyword:"minLength",params:{limit: 1},message:"must NOT have fewer than 1 characters"};
if(vErrors === null){
vErrors = [err89];
}
else {
vErrors.push(err89);
}
errors++;
}
}
else {
const err90 = {instancePath:instancePath+"/terminal",schemaPath:"#/oneOf/10/properties/terminal/type",keyword:"type",params:{type: "string"},message:"must be string"};
if(vErrors === null){
vErrors = [err90];
}
else {
vErrors.push(err90);
}
errors++;
}
}
if(data.where !== undefined){
let data32 = data.where;
if(Array.isArray(data32)){
const len2 = data32.length;
for(let i2=0; i2<len2; i2++){
if(!(validate17(data32[i2], {instancePath:instancePath+"/where/" + i2,parentData:data32,parentDataProperty:i2,rootData}))){
vErrors = vErrors === null ? validate17.errors : vErrors.concat(validate17.errors);
errors = vErrors.length;
}
}
}
else {
const err91 = {instancePath:instancePath+"/where",schemaPath:"#/oneOf/10/properties/where/type",keyword:"type",params:{type: "array"},message:"must be array"};
if(vErrors === null){
vErrors = [err91];
}
else {
vErrors.push(err91);
}
errors++;
}
}
}
else {
const err92 = {instancePath,schemaPath:"#/oneOf/10/type",keyword:"type",params:{type: "object"},message:"must be object"};
if(vErrors === null){
vErrors = [err92];
}
else {
vErrors.push(err92);
}
errors++;
}
var _valid0 = _errs71 === errors;
if(_valid0 && valid0){
valid0 = false;
passing0 = [passing0, 10];
}
else {
if(_valid0){
valid0 = true;
passing0 = 10;
}
}
}
}
}
}
}
}
}
}
}
if(!valid0){
const err93 = {instancePath,schemaPath:"#/oneOf",keyword:"oneOf",params:{passingSchemas: passing0},message:"must match exactly one schema in oneOf"};
if(vErrors === null){
vErrors = [err93];
}
else {
vErrors.push(err93);
}
errors++;
}
else {
errors = _errs0;
if(vErrors !== null){
if(_errs0){
vErrors.length = _errs0;
}
else {
vErrors = null;
}
}
}
validate15.errors = vErrors;
return errors === 0;
}


function validate10(data, {instancePath="", parentData, parentDataProperty, rootData=data}={}){
let vErrors = null;
let errors = 0;
if(data && typeof data == "object" && !Array.isArray(data)){
if(data.version === undefined){
const err0 = {instancePath,schemaPath:"#/required",keyword:"required",params:{missingProperty: "version"},message:"must have required property '"+"version"+"'"};
if(vErrors === null){
vErrors = [err0];
}
else {
vErrors.push(err0);
}
errors++;
}
if(data.id === undefined){
const err1 = {instancePath,schemaPath:"#/required",keyword:"required",params:{missingProperty: "id"},message:"must have required property '"+"id"+"'"};
if(vErrors === null){
vErrors = [err1];
}
else {
vErrors.push(err1);
}
errors++;
}
if(data.steps === undefined){
const err2 = {instancePath,schemaPath:"#/required",keyword:"required",params:{missingProperty: "steps"},message:"must have required property '"+"steps"+"'"};
if(vErrors === null){
vErrors = [err2];
}
else {
vErrors.push(err2);
}
errors++;
}
for(const key0 in data){
if(!((((key0 === "version") || (key0 === "id")) || (key0 === "setup")) || (key0 === "steps"))){
const err3 = {instancePath,schemaPath:"#/additionalProperties",keyword:"additionalProperties",params:{additionalProperty: key0},message:"must NOT have additional properties"};
if(vErrors === null){
vErrors = [err3];
}
else {
vErrors.push(err3);
}
errors++;
}
}
if(data.version !== undefined){
if(1 !== data.version){
const err4 = {instancePath:instancePath+"/version",schemaPath:"#/properties/version/const",keyword:"const",params:{allowedValue: 1},message:"must be equal to constant"};
if(vErrors === null){
vErrors = [err4];
}
else {
vErrors.push(err4);
}
errors++;
}
}
if(data.id !== undefined){
let data1 = data.id;
if(typeof data1 === "string"){
if(func2(data1) < 1){
const err5 = {instancePath:instancePath+"/id",schemaPath:"#/properties/id/minLength",keyword:"minLength",params:{limit: 1},message:"must NOT have fewer than 1 characters"};
if(vErrors === null){
vErrors = [err5];
}
else {
vErrors.push(err5);
}
errors++;
}
}
else {
const err6 = {instancePath:instancePath+"/id",schemaPath:"#/properties/id/type",keyword:"type",params:{type: "string"},message:"must be string"};
if(vErrors === null){
vErrors = [err6];
}
else {
vErrors.push(err6);
}
errors++;
}
}
if(data.setup !== undefined){
let data2 = data.setup;
if(Array.isArray(data2)){
const len0 = data2.length;
for(let i0=0; i0<len0; i0++){
let data3 = data2[i0];
const _errs8 = errors;
let valid3 = false;
let passing0 = null;
const _errs9 = errors;
if(data3 && typeof data3 == "object" && !Array.isArray(data3)){
if(data3.type === undefined){
const err7 = {instancePath:instancePath+"/setup/" + i0,schemaPath:"#/properties/setup/items/oneOf/0/required",keyword:"required",params:{missingProperty: "type"},message:"must have required property '"+"type"+"'"};
if(vErrors === null){
vErrors = [err7];
}
else {
vErrors.push(err7);
}
errors++;
}
if(data3.resource === undefined){
const err8 = {instancePath:instancePath+"/setup/" + i0,schemaPath:"#/properties/setup/items/oneOf/0/required",keyword:"required",params:{missingProperty: "resource"},message:"must have required property '"+"resource"+"'"};
if(vErrors === null){
vErrors = [err8];
}
else {
vErrors.push(err8);
}
errors++;
}
if(data3.bind === undefined){
const err9 = {instancePath:instancePath+"/setup/" + i0,schemaPath:"#/properties/setup/items/oneOf/0/required",keyword:"required",params:{missingProperty: "bind"},message:"must have required property '"+"bind"+"'"};
if(vErrors === null){
vErrors = [err9];
}
else {
vErrors.push(err9);
}
errors++;
}
if(data3.body === undefined){
const err10 = {instancePath:instancePath+"/setup/" + i0,schemaPath:"#/properties/setup/items/oneOf/0/required",keyword:"required",params:{missingProperty: "body"},message:"must have required property '"+"body"+"'"};
if(vErrors === null){
vErrors = [err10];
}
else {
vErrors.push(err10);
}
errors++;
}
for(const key1 in data3){
if(!((((key1 === "type") || (key1 === "resource")) || (key1 === "bind")) || (key1 === "body"))){
const err11 = {instancePath:instancePath+"/setup/" + i0,schemaPath:"#/properties/setup/items/oneOf/0/additionalProperties",keyword:"additionalProperties",params:{additionalProperty: key1},message:"must NOT have additional properties"};
if(vErrors === null){
vErrors = [err11];
}
else {
vErrors.push(err11);
}
errors++;
}
}
if(data3.type !== undefined){
if("create" !== data3.type){
const err12 = {instancePath:instancePath+"/setup/" + i0+"/type",schemaPath:"#/properties/setup/items/oneOf/0/properties/type/const",keyword:"const",params:{allowedValue: "create"},message:"must be equal to constant"};
if(vErrors === null){
vErrors = [err12];
}
else {
vErrors.push(err12);
}
errors++;
}
}
if(data3.resource !== undefined){
let data5 = data3.resource;
if(!((((data5 === "paths") || (data5 === "parcels")) || (data5 === "zones")) || (data5 === "buildings"))){
const err13 = {instancePath:instancePath+"/setup/" + i0+"/resource",schemaPath:"#/properties/setup/items/oneOf/0/properties/resource/enum",keyword:"enum",params:{allowedValues: schema11.properties.setup.items.oneOf[0].properties.resource.enum},message:"must be equal to one of the allowed values"};
if(vErrors === null){
vErrors = [err13];
}
else {
vErrors.push(err13);
}
errors++;
}
}
if(data3.bind !== undefined){
let data6 = data3.bind;
if(typeof data6 === "string"){
if(func2(data6) < 1){
const err14 = {instancePath:instancePath+"/setup/" + i0+"/bind",schemaPath:"#/properties/setup/items/oneOf/0/properties/bind/minLength",keyword:"minLength",params:{limit: 1},message:"must NOT have fewer than 1 characters"};
if(vErrors === null){
vErrors = [err14];
}
else {
vErrors.push(err14);
}
errors++;
}
}
else {
const err15 = {instancePath:instancePath+"/setup/" + i0+"/bind",schemaPath:"#/properties/setup/items/oneOf/0/properties/bind/type",keyword:"type",params:{type: "string"},message:"must be string"};
if(vErrors === null){
vErrors = [err15];
}
else {
vErrors.push(err15);
}
errors++;
}
}
if(data3.body !== undefined){
let data7 = data3.body;
if(data7 && typeof data7 == "object" && !Array.isArray(data7)){
for(const key2 in data7){
if(!(validate11(data7[key2], {instancePath:instancePath+"/setup/" + i0+"/body/" + key2.replace(/~/g, "~0").replace(/\//g, "~1"),parentData:data7,parentDataProperty:key2,rootData}))){
vErrors = vErrors === null ? validate11.errors : vErrors.concat(validate11.errors);
errors = vErrors.length;
}
}
}
else {
const err16 = {instancePath:instancePath+"/setup/" + i0+"/body",schemaPath:"#/properties/setup/items/oneOf/0/properties/body/type",keyword:"type",params:{type: "object"},message:"must be object"};
if(vErrors === null){
vErrors = [err16];
}
else {
vErrors.push(err16);
}
errors++;
}
}
}
else {
const err17 = {instancePath:instancePath+"/setup/" + i0,schemaPath:"#/properties/setup/items/oneOf/0/type",keyword:"type",params:{type: "object"},message:"must be object"};
if(vErrors === null){
vErrors = [err17];
}
else {
vErrors.push(err17);
}
errors++;
}
var _valid0 = _errs9 === errors;
if(_valid0){
valid3 = true;
passing0 = 0;
}
const _errs20 = errors;
if(data3 && typeof data3 == "object" && !Array.isArray(data3)){
if(data3.type === undefined){
const err18 = {instancePath:instancePath+"/setup/" + i0,schemaPath:"#/properties/setup/items/oneOf/1/required",keyword:"required",params:{missingProperty: "type"},message:"must have required property '"+"type"+"'"};
if(vErrors === null){
vErrors = [err18];
}
else {
vErrors.push(err18);
}
errors++;
}
if(data3.target === undefined){
const err19 = {instancePath:instancePath+"/setup/" + i0,schemaPath:"#/properties/setup/items/oneOf/1/required",keyword:"required",params:{missingProperty: "target"},message:"must have required property '"+"target"+"'"};
if(vErrors === null){
vErrors = [err19];
}
else {
vErrors.push(err19);
}
errors++;
}
for(const key3 in data3){
if(!((key3 === "type") || (key3 === "target"))){
const err20 = {instancePath:instancePath+"/setup/" + i0,schemaPath:"#/properties/setup/items/oneOf/1/additionalProperties",keyword:"additionalProperties",params:{additionalProperty: key3},message:"must NOT have additional properties"};
if(vErrors === null){
vErrors = [err20];
}
else {
vErrors.push(err20);
}
errors++;
}
}
if(data3.type !== undefined){
if("completeConstruction" !== data3.type){
const err21 = {instancePath:instancePath+"/setup/" + i0+"/type",schemaPath:"#/properties/setup/items/oneOf/1/properties/type/const",keyword:"const",params:{allowedValue: "completeConstruction"},message:"must be equal to constant"};
if(vErrors === null){
vErrors = [err21];
}
else {
vErrors.push(err21);
}
errors++;
}
}
if(data3.target !== undefined){
let data10 = data3.target;
if(typeof data10 === "string"){
if(func2(data10) < 1){
const err22 = {instancePath:instancePath+"/setup/" + i0+"/target",schemaPath:"#/properties/setup/items/oneOf/1/properties/target/minLength",keyword:"minLength",params:{limit: 1},message:"must NOT have fewer than 1 characters"};
if(vErrors === null){
vErrors = [err22];
}
else {
vErrors.push(err22);
}
errors++;
}
}
else {
const err23 = {instancePath:instancePath+"/setup/" + i0+"/target",schemaPath:"#/properties/setup/items/oneOf/1/properties/target/type",keyword:"type",params:{type: "string"},message:"must be string"};
if(vErrors === null){
vErrors = [err23];
}
else {
vErrors.push(err23);
}
errors++;
}
}
}
else {
const err24 = {instancePath:instancePath+"/setup/" + i0,schemaPath:"#/properties/setup/items/oneOf/1/type",keyword:"type",params:{type: "object"},message:"must be object"};
if(vErrors === null){
vErrors = [err24];
}
else {
vErrors.push(err24);
}
errors++;
}
var _valid0 = _errs20 === errors;
if(_valid0 && valid3){
valid3 = false;
passing0 = [passing0, 1];
}
else {
if(_valid0){
valid3 = true;
passing0 = 1;
}
const _errs26 = errors;
if(data3 && typeof data3 == "object" && !Array.isArray(data3)){
if(data3.type === undefined){
const err25 = {instancePath:instancePath+"/setup/" + i0,schemaPath:"#/properties/setup/items/oneOf/2/required",keyword:"required",params:{missingProperty: "type"},message:"must have required property '"+"type"+"'"};
if(vErrors === null){
vErrors = [err25];
}
else {
vErrors.push(err25);
}
errors++;
}
for(const key4 in data3){
if(!(key4 === "type")){
const err26 = {instancePath:instancePath+"/setup/" + i0,schemaPath:"#/properties/setup/items/oneOf/2/additionalProperties",keyword:"additionalProperties",params:{additionalProperty: key4},message:"must NOT have additional properties"};
if(vErrors === null){
vErrors = [err26];
}
else {
vErrors.push(err26);
}
errors++;
}
}
if(data3.type !== undefined){
if("reload" !== data3.type){
const err27 = {instancePath:instancePath+"/setup/" + i0+"/type",schemaPath:"#/properties/setup/items/oneOf/2/properties/type/const",keyword:"const",params:{allowedValue: "reload"},message:"must be equal to constant"};
if(vErrors === null){
vErrors = [err27];
}
else {
vErrors.push(err27);
}
errors++;
}
}
}
else {
const err28 = {instancePath:instancePath+"/setup/" + i0,schemaPath:"#/properties/setup/items/oneOf/2/type",keyword:"type",params:{type: "object"},message:"must be object"};
if(vErrors === null){
vErrors = [err28];
}
else {
vErrors.push(err28);
}
errors++;
}
var _valid0 = _errs26 === errors;
if(_valid0 && valid3){
valid3 = false;
passing0 = [passing0, 2];
}
else {
if(_valid0){
valid3 = true;
passing0 = 2;
}
const _errs30 = errors;
if(data3 && typeof data3 == "object" && !Array.isArray(data3)){
if(data3.type === undefined){
const err29 = {instancePath:instancePath+"/setup/" + i0,schemaPath:"#/properties/setup/items/oneOf/3/required",keyword:"required",params:{missingProperty: "type"},message:"must have required property '"+"type"+"'"};
if(vErrors === null){
vErrors = [err29];
}
else {
vErrors.push(err29);
}
errors++;
}
if(data3.scenario === undefined){
const err30 = {instancePath:instancePath+"/setup/" + i0,schemaPath:"#/properties/setup/items/oneOf/3/required",keyword:"required",params:{missingProperty: "scenario"},message:"must have required property '"+"scenario"+"'"};
if(vErrors === null){
vErrors = [err30];
}
else {
vErrors.push(err30);
}
errors++;
}
if(data3.action === undefined){
const err31 = {instancePath:instancePath+"/setup/" + i0,schemaPath:"#/properties/setup/items/oneOf/3/required",keyword:"required",params:{missingProperty: "action"},message:"must have required property '"+"action"+"'"};
if(vErrors === null){
vErrors = [err31];
}
else {
vErrors.push(err31);
}
errors++;
}
for(const key5 in data3){
if(!(((key5 === "type") || (key5 === "scenario")) || (key5 === "action"))){
const err32 = {instancePath:instancePath+"/setup/" + i0,schemaPath:"#/properties/setup/items/oneOf/3/additionalProperties",keyword:"additionalProperties",params:{additionalProperty: key5},message:"must NOT have additional properties"};
if(vErrors === null){
vErrors = [err32];
}
else {
vErrors.push(err32);
}
errors++;
}
}
if(data3.type !== undefined){
if("scenarioAction" !== data3.type){
const err33 = {instancePath:instancePath+"/setup/" + i0+"/type",schemaPath:"#/properties/setup/items/oneOf/3/properties/type/const",keyword:"const",params:{allowedValue: "scenarioAction"},message:"must be equal to constant"};
if(vErrors === null){
vErrors = [err33];
}
else {
vErrors.push(err33);
}
errors++;
}
}
if(data3.scenario !== undefined){
if(!(data3.scenario === "controls")){
const err34 = {instancePath:instancePath+"/setup/" + i0+"/scenario",schemaPath:"#/properties/setup/items/oneOf/3/properties/scenario/enum",keyword:"enum",params:{allowedValues: schema11.properties.setup.items.oneOf[3].properties.scenario.enum},message:"must be equal to one of the allowed values"};
if(vErrors === null){
vErrors = [err34];
}
else {
vErrors.push(err34);
}
errors++;
}
}
if(data3.action !== undefined){
let data14 = data3.action;
if(typeof data14 === "string"){
if(func2(data14) < 1){
const err35 = {instancePath:instancePath+"/setup/" + i0+"/action",schemaPath:"#/properties/setup/items/oneOf/3/properties/action/minLength",keyword:"minLength",params:{limit: 1},message:"must NOT have fewer than 1 characters"};
if(vErrors === null){
vErrors = [err35];
}
else {
vErrors.push(err35);
}
errors++;
}
}
else {
const err36 = {instancePath:instancePath+"/setup/" + i0+"/action",schemaPath:"#/properties/setup/items/oneOf/3/properties/action/type",keyword:"type",params:{type: "string"},message:"must be string"};
if(vErrors === null){
vErrors = [err36];
}
else {
vErrors.push(err36);
}
errors++;
}
}
}
else {
const err37 = {instancePath:instancePath+"/setup/" + i0,schemaPath:"#/properties/setup/items/oneOf/3/type",keyword:"type",params:{type: "object"},message:"must be object"};
if(vErrors === null){
vErrors = [err37];
}
else {
vErrors.push(err37);
}
errors++;
}
var _valid0 = _errs30 === errors;
if(_valid0 && valid3){
valid3 = false;
passing0 = [passing0, 3];
}
else {
if(_valid0){
valid3 = true;
passing0 = 3;
}
}
}
}
if(!valid3){
const err38 = {instancePath:instancePath+"/setup/" + i0,schemaPath:"#/properties/setup/items/oneOf",keyword:"oneOf",params:{passingSchemas: passing0},message:"must match exactly one schema in oneOf"};
if(vErrors === null){
vErrors = [err38];
}
else {
vErrors.push(err38);
}
errors++;
}
else {
errors = _errs8;
if(vErrors !== null){
if(_errs8){
vErrors.length = _errs8;
}
else {
vErrors = null;
}
}
}
}
}
else {
const err39 = {instancePath:instancePath+"/setup",schemaPath:"#/properties/setup/type",keyword:"type",params:{type: "array"},message:"must be array"};
if(vErrors === null){
vErrors = [err39];
}
else {
vErrors.push(err39);
}
errors++;
}
}
if(data.steps !== undefined){
let data15 = data.steps;
if(Array.isArray(data15)){
const len1 = data15.length;
for(let i1=0; i1<len1; i1++){
let data16 = data15[i1];
if(data16 && typeof data16 == "object" && !Array.isArray(data16)){
if(data16.id === undefined){
const err40 = {instancePath:instancePath+"/steps/" + i1,schemaPath:"#/properties/steps/items/required",keyword:"required",params:{missingProperty: "id"},message:"must have required property '"+"id"+"'"};
if(vErrors === null){
vErrors = [err40];
}
else {
vErrors.push(err40);
}
errors++;
}
if(data16.legacyStep === undefined){
const err41 = {instancePath:instancePath+"/steps/" + i1,schemaPath:"#/properties/steps/items/required",keyword:"required",params:{missingProperty: "legacyStep"},message:"must have required property '"+"legacyStep"+"'"};
if(vErrors === null){
vErrors = [err41];
}
else {
vErrors.push(err41);
}
errors++;
}
if(data16.phases === undefined){
const err42 = {instancePath:instancePath+"/steps/" + i1,schemaPath:"#/properties/steps/items/required",keyword:"required",params:{missingProperty: "phases"},message:"must have required property '"+"phases"+"'"};
if(vErrors === null){
vErrors = [err42];
}
else {
vErrors.push(err42);
}
errors++;
}
for(const key6 in data16){
if(!((((((key6 === "id") || (key6 === "legacyStep")) || (key6 === "phases")) || (key6 === "beforeCheck")) || (key6 === "complete")) || (key6 === "afterCheck"))){
const err43 = {instancePath:instancePath+"/steps/" + i1,schemaPath:"#/properties/steps/items/additionalProperties",keyword:"additionalProperties",params:{additionalProperty: key6},message:"must NOT have additional properties"};
if(vErrors === null){
vErrors = [err43];
}
else {
vErrors.push(err43);
}
errors++;
}
}
if(data16.id !== undefined){
let data17 = data16.id;
if(typeof data17 === "string"){
if(func2(data17) < 1){
const err44 = {instancePath:instancePath+"/steps/" + i1+"/id",schemaPath:"#/properties/steps/items/properties/id/minLength",keyword:"minLength",params:{limit: 1},message:"must NOT have fewer than 1 characters"};
if(vErrors === null){
vErrors = [err44];
}
else {
vErrors.push(err44);
}
errors++;
}
}
else {
const err45 = {instancePath:instancePath+"/steps/" + i1+"/id",schemaPath:"#/properties/steps/items/properties/id/type",keyword:"type",params:{type: "string"},message:"must be string"};
if(vErrors === null){
vErrors = [err45];
}
else {
vErrors.push(err45);
}
errors++;
}
}
if(data16.legacyStep !== undefined){
let data18 = data16.legacyStep;
if(!((typeof data18 == "number") && (!(data18 % 1) && !isNaN(data18)))){
const err46 = {instancePath:instancePath+"/steps/" + i1+"/legacyStep",schemaPath:"#/properties/steps/items/properties/legacyStep/type",keyword:"type",params:{type: "integer"},message:"must be integer"};
if(vErrors === null){
vErrors = [err46];
}
else {
vErrors.push(err46);
}
errors++;
}
if(typeof data18 == "number"){
if(data18 < 1 || isNaN(data18)){
const err47 = {instancePath:instancePath+"/steps/" + i1+"/legacyStep",schemaPath:"#/properties/steps/items/properties/legacyStep/minimum",keyword:"minimum",params:{comparison: ">=", limit: 1},message:"must be >= 1"};
if(vErrors === null){
vErrors = [err47];
}
else {
vErrors.push(err47);
}
errors++;
}
}
}
if(data16.phases !== undefined){
let data19 = data16.phases;
if(Array.isArray(data19)){
if(data19.length < 1){
const err48 = {instancePath:instancePath+"/steps/" + i1+"/phases",schemaPath:"#/properties/steps/items/properties/phases/minItems",keyword:"minItems",params:{limit: 1},message:"must NOT have fewer than 1 items"};
if(vErrors === null){
vErrors = [err48];
}
else {
vErrors.push(err48);
}
errors++;
}
const len2 = data19.length;
for(let i2=0; i2<len2; i2++){
let data20 = data19[i2];
if(data20 && typeof data20 == "object" && !Array.isArray(data20)){
if(data20.id === undefined){
const err49 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2,schemaPath:"#/properties/steps/items/properties/phases/items/required",keyword:"required",params:{missingProperty: "id"},message:"must have required property '"+"id"+"'"};
if(vErrors === null){
vErrors = [err49];
}
else {
vErrors.push(err49);
}
errors++;
}
if(data20.textKey === undefined){
const err50 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2,schemaPath:"#/properties/steps/items/properties/phases/items/required",keyword:"required",params:{missingProperty: "textKey"},message:"must have required property '"+"textKey"+"'"};
if(vErrors === null){
vErrors = [err50];
}
else {
vErrors.push(err50);
}
errors++;
}
if(data20.ui === undefined){
const err51 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2,schemaPath:"#/properties/steps/items/properties/phases/items/required",keyword:"required",params:{missingProperty: "ui"},message:"must have required property '"+"ui"+"'"};
if(vErrors === null){
vErrors = [err51];
}
else {
vErrors.push(err51);
}
errors++;
}
if(data20.world === undefined){
const err52 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2,schemaPath:"#/properties/steps/items/properties/phases/items/required",keyword:"required",params:{missingProperty: "world"},message:"must have required property '"+"world"+"'"};
if(vErrors === null){
vErrors = [err52];
}
else {
vErrors.push(err52);
}
errors++;
}
if(data20.until === undefined){
const err53 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2,schemaPath:"#/properties/steps/items/properties/phases/items/required",keyword:"required",params:{missingProperty: "until"},message:"must have required property '"+"until"+"'"};
if(vErrors === null){
vErrors = [err53];
}
else {
vErrors.push(err53);
}
errors++;
}
for(const key7 in data20){
if(!(((((key7 === "id") || (key7 === "textKey")) || (key7 === "ui")) || (key7 === "world")) || (key7 === "until"))){
const err54 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2,schemaPath:"#/properties/steps/items/properties/phases/items/additionalProperties",keyword:"additionalProperties",params:{additionalProperty: key7},message:"must NOT have additional properties"};
if(vErrors === null){
vErrors = [err54];
}
else {
vErrors.push(err54);
}
errors++;
}
}
if(data20.id !== undefined){
let data21 = data20.id;
if(typeof data21 === "string"){
if(func2(data21) < 1){
const err55 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/id",schemaPath:"#/properties/steps/items/properties/phases/items/properties/id/minLength",keyword:"minLength",params:{limit: 1},message:"must NOT have fewer than 1 characters"};
if(vErrors === null){
vErrors = [err55];
}
else {
vErrors.push(err55);
}
errors++;
}
}
else {
const err56 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/id",schemaPath:"#/properties/steps/items/properties/phases/items/properties/id/type",keyword:"type",params:{type: "string"},message:"must be string"};
if(vErrors === null){
vErrors = [err56];
}
else {
vErrors.push(err56);
}
errors++;
}
}
if(data20.textKey !== undefined){
let data22 = data20.textKey;
if(typeof data22 === "string"){
if(func2(data22) < 1){
const err57 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/textKey",schemaPath:"#/properties/steps/items/properties/phases/items/properties/textKey/minLength",keyword:"minLength",params:{limit: 1},message:"must NOT have fewer than 1 characters"};
if(vErrors === null){
vErrors = [err57];
}
else {
vErrors.push(err57);
}
errors++;
}
}
else {
const err58 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/textKey",schemaPath:"#/properties/steps/items/properties/phases/items/properties/textKey/type",keyword:"type",params:{type: "string"},message:"must be string"};
if(vErrors === null){
vErrors = [err58];
}
else {
vErrors.push(err58);
}
errors++;
}
}
if(data20.ui !== undefined){
let data23 = data20.ui;
if(data23 && typeof data23 == "object" && !Array.isArray(data23)){
if(data23.policy === undefined){
const err59 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/ui",schemaPath:"#/properties/steps/items/properties/phases/items/properties/ui/required",keyword:"required",params:{missingProperty: "policy"},message:"must have required property '"+"policy"+"'"};
if(vErrors === null){
vErrors = [err59];
}
else {
vErrors.push(err59);
}
errors++;
}
if(data23.allow === undefined){
const err60 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/ui",schemaPath:"#/properties/steps/items/properties/phases/items/properties/ui/required",keyword:"required",params:{missingProperty: "allow"},message:"must have required property '"+"allow"+"'"};
if(vErrors === null){
vErrors = [err60];
}
else {
vErrors.push(err60);
}
errors++;
}
if(data23.highlight === undefined){
const err61 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/ui",schemaPath:"#/properties/steps/items/properties/phases/items/properties/ui/required",keyword:"required",params:{missingProperty: "highlight"},message:"must have required property '"+"highlight"+"'"};
if(vErrors === null){
vErrors = [err61];
}
else {
vErrors.push(err61);
}
errors++;
}
for(const key8 in data23){
if(!((((key8 === "policy") || (key8 === "hideLayer")) || (key8 === "allow")) || (key8 === "highlight"))){
const err62 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/ui",schemaPath:"#/properties/steps/items/properties/phases/items/properties/ui/additionalProperties",keyword:"additionalProperties",params:{additionalProperty: key8},message:"must NOT have additional properties"};
if(vErrors === null){
vErrors = [err62];
}
else {
vErrors.push(err62);
}
errors++;
}
}
if(data23.policy !== undefined){
let data24 = data23.policy;
if(!(((data24 === "highlight") || (data24 === "related")) || (data24 === "strict"))){
const err63 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/ui/policy",schemaPath:"#/properties/steps/items/properties/phases/items/properties/ui/properties/policy/enum",keyword:"enum",params:{allowedValues: schema11.properties.steps.items.properties.phases.items.properties.ui.properties.policy.enum},message:"must be equal to one of the allowed values"};
if(vErrors === null){
vErrors = [err63];
}
else {
vErrors.push(err63);
}
errors++;
}
}
if(data23.hideLayer !== undefined){
if("alert" !== data23.hideLayer){
const err64 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/ui/hideLayer",schemaPath:"#/properties/steps/items/properties/phases/items/properties/ui/properties/hideLayer/const",keyword:"const",params:{allowedValue: "alert"},message:"must be equal to constant"};
if(vErrors === null){
vErrors = [err64];
}
else {
vErrors.push(err64);
}
errors++;
}
}
if(data23.allow !== undefined){
let data26 = data23.allow;
if(Array.isArray(data26)){
const len3 = data26.length;
for(let i3=0; i3<len3; i3++){
let data27 = data26[i3];
if(typeof data27 === "string"){
if(func2(data27) < 1){
const err65 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/ui/allow/" + i3,schemaPath:"#/properties/steps/items/properties/phases/items/properties/ui/properties/allow/items/minLength",keyword:"minLength",params:{limit: 1},message:"must NOT have fewer than 1 characters"};
if(vErrors === null){
vErrors = [err65];
}
else {
vErrors.push(err65);
}
errors++;
}
}
else {
const err66 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/ui/allow/" + i3,schemaPath:"#/properties/steps/items/properties/phases/items/properties/ui/properties/allow/items/type",keyword:"type",params:{type: "string"},message:"must be string"};
if(vErrors === null){
vErrors = [err66];
}
else {
vErrors.push(err66);
}
errors++;
}
}
}
else {
const err67 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/ui/allow",schemaPath:"#/properties/steps/items/properties/phases/items/properties/ui/properties/allow/type",keyword:"type",params:{type: "array"},message:"must be array"};
if(vErrors === null){
vErrors = [err67];
}
else {
vErrors.push(err67);
}
errors++;
}
}
if(data23.highlight !== undefined){
let data28 = data23.highlight;
if(Array.isArray(data28)){
const len4 = data28.length;
for(let i4=0; i4<len4; i4++){
let data29 = data28[i4];
if(typeof data29 === "string"){
if(func2(data29) < 1){
const err68 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/ui/highlight/" + i4,schemaPath:"#/properties/steps/items/properties/phases/items/properties/ui/properties/highlight/items/minLength",keyword:"minLength",params:{limit: 1},message:"must NOT have fewer than 1 characters"};
if(vErrors === null){
vErrors = [err68];
}
else {
vErrors.push(err68);
}
errors++;
}
}
else {
const err69 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/ui/highlight/" + i4,schemaPath:"#/properties/steps/items/properties/phases/items/properties/ui/properties/highlight/items/type",keyword:"type",params:{type: "string"},message:"must be string"};
if(vErrors === null){
vErrors = [err69];
}
else {
vErrors.push(err69);
}
errors++;
}
}
}
else {
const err70 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/ui/highlight",schemaPath:"#/properties/steps/items/properties/phases/items/properties/ui/properties/highlight/type",keyword:"type",params:{type: "array"},message:"must be array"};
if(vErrors === null){
vErrors = [err70];
}
else {
vErrors.push(err70);
}
errors++;
}
}
}
else {
const err71 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/ui",schemaPath:"#/properties/steps/items/properties/phases/items/properties/ui/type",keyword:"type",params:{type: "object"},message:"must be object"};
if(vErrors === null){
vErrors = [err71];
}
else {
vErrors.push(err71);
}
errors++;
}
}
if(data20.world !== undefined){
let data30 = data20.world;
if(data30 && typeof data30 == "object" && !Array.isArray(data30)){
if(data30.mode === undefined){
const err72 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/world",schemaPath:"#/properties/steps/items/properties/phases/items/properties/world/required",keyword:"required",params:{missingProperty: "mode"},message:"must have required property '"+"mode"+"'"};
if(vErrors === null){
vErrors = [err72];
}
else {
vErrors.push(err72);
}
errors++;
}
for(const key9 in data30){
if(!((((((key9 === "mode") || (key9 === "markers")) || (key9 === "path")) || (key9 === "building")) || (key9 === "camera")) || (key9 === "night"))){
const err73 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/world",schemaPath:"#/properties/steps/items/properties/phases/items/properties/world/additionalProperties",keyword:"additionalProperties",params:{additionalProperty: key9},message:"must NOT have additional properties"};
if(vErrors === null){
vErrors = [err73];
}
else {
vErrors.push(err73);
}
errors++;
}
}
if(data30.mode !== undefined){
let data31 = data30.mode;
if(!(((data31 === "observe") || (data31 === "blocked")) || (data31 === "path"))){
const err74 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/world/mode",schemaPath:"#/properties/steps/items/properties/phases/items/properties/world/properties/mode/enum",keyword:"enum",params:{allowedValues: schema11.properties.steps.items.properties.phases.items.properties.world.properties.mode.enum},message:"must be equal to one of the allowed values"};
if(vErrors === null){
vErrors = [err74];
}
else {
vErrors.push(err74);
}
errors++;
}
}
if(data30.markers !== undefined){
let data32 = data30.markers;
if(Array.isArray(data32)){
const len5 = data32.length;
for(let i5=0; i5<len5; i5++){
let data33 = data32[i5];
if(Array.isArray(data33)){
if(data33.length > 3){
const err75 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/world/markers/" + i5,schemaPath:"#/properties/steps/items/properties/phases/items/properties/world/properties/markers/items/maxItems",keyword:"maxItems",params:{limit: 3},message:"must NOT have more than 3 items"};
if(vErrors === null){
vErrors = [err75];
}
else {
vErrors.push(err75);
}
errors++;
}
if(data33.length < 3){
const err76 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/world/markers/" + i5,schemaPath:"#/properties/steps/items/properties/phases/items/properties/world/properties/markers/items/minItems",keyword:"minItems",params:{limit: 3},message:"must NOT have fewer than 3 items"};
if(vErrors === null){
vErrors = [err76];
}
else {
vErrors.push(err76);
}
errors++;
}
const len6 = data33.length;
for(let i6=0; i6<len6; i6++){
if(!(typeof data33[i6] == "number")){
const err77 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/world/markers/" + i5+"/" + i6,schemaPath:"#/properties/steps/items/properties/phases/items/properties/world/properties/markers/items/items/type",keyword:"type",params:{type: "number"},message:"must be number"};
if(vErrors === null){
vErrors = [err77];
}
else {
vErrors.push(err77);
}
errors++;
}
}
}
else {
const err78 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/world/markers/" + i5,schemaPath:"#/properties/steps/items/properties/phases/items/properties/world/properties/markers/items/type",keyword:"type",params:{type: "array"},message:"must be array"};
if(vErrors === null){
vErrors = [err78];
}
else {
vErrors.push(err78);
}
errors++;
}
}
}
else {
const err79 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/world/markers",schemaPath:"#/properties/steps/items/properties/phases/items/properties/world/properties/markers/type",keyword:"type",params:{type: "array"},message:"must be array"};
if(vErrors === null){
vErrors = [err79];
}
else {
vErrors.push(err79);
}
errors++;
}
}
if(data30.path !== undefined){
let data35 = data30.path;
if(data35 && typeof data35 == "object" && !Array.isArray(data35)){
if(data35.points === undefined){
const err80 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/world/path",schemaPath:"#/properties/steps/items/properties/phases/items/properties/world/properties/path/required",keyword:"required",params:{missingProperty: "points"},message:"must have required property '"+"points"+"'"};
if(vErrors === null){
vErrors = [err80];
}
else {
vErrors.push(err80);
}
errors++;
}
if(data35.radius === undefined){
const err81 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/world/path",schemaPath:"#/properties/steps/items/properties/phases/items/properties/world/properties/path/required",keyword:"required",params:{missingProperty: "radius"},message:"must have required property '"+"radius"+"'"};
if(vErrors === null){
vErrors = [err81];
}
else {
vErrors.push(err81);
}
errors++;
}
if(data35.variant === undefined){
const err82 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/world/path",schemaPath:"#/properties/steps/items/properties/phases/items/properties/world/properties/path/required",keyword:"required",params:{missingProperty: "variant"},message:"must have required property '"+"variant"+"'"};
if(vErrors === null){
vErrors = [err82];
}
else {
vErrors.push(err82);
}
errors++;
}
for(const key10 in data35){
if(!(((((key10 === "points") || (key10 === "radius")) || (key10 === "variant")) || (key10 === "auto")) || (key10 === "bind"))){
const err83 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/world/path",schemaPath:"#/properties/steps/items/properties/phases/items/properties/world/properties/path/additionalProperties",keyword:"additionalProperties",params:{additionalProperty: key10},message:"must NOT have additional properties"};
if(vErrors === null){
vErrors = [err83];
}
else {
vErrors.push(err83);
}
errors++;
}
}
if(data35.points !== undefined){
let data36 = data35.points;
if(Array.isArray(data36)){
if(data36.length > 2){
const err84 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/world/path/points",schemaPath:"#/properties/steps/items/properties/phases/items/properties/world/properties/path/properties/points/maxItems",keyword:"maxItems",params:{limit: 2},message:"must NOT have more than 2 items"};
if(vErrors === null){
vErrors = [err84];
}
else {
vErrors.push(err84);
}
errors++;
}
if(data36.length < 2){
const err85 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/world/path/points",schemaPath:"#/properties/steps/items/properties/phases/items/properties/world/properties/path/properties/points/minItems",keyword:"minItems",params:{limit: 2},message:"must NOT have fewer than 2 items"};
if(vErrors === null){
vErrors = [err85];
}
else {
vErrors.push(err85);
}
errors++;
}
const len7 = data36.length;
for(let i7=0; i7<len7; i7++){
let data37 = data36[i7];
if(Array.isArray(data37)){
if(data37.length > 3){
const err86 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/world/path/points/" + i7,schemaPath:"#/properties/steps/items/properties/phases/items/properties/world/properties/path/properties/points/items/maxItems",keyword:"maxItems",params:{limit: 3},message:"must NOT have more than 3 items"};
if(vErrors === null){
vErrors = [err86];
}
else {
vErrors.push(err86);
}
errors++;
}
if(data37.length < 3){
const err87 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/world/path/points/" + i7,schemaPath:"#/properties/steps/items/properties/phases/items/properties/world/properties/path/properties/points/items/minItems",keyword:"minItems",params:{limit: 3},message:"must NOT have fewer than 3 items"};
if(vErrors === null){
vErrors = [err87];
}
else {
vErrors.push(err87);
}
errors++;
}
const len8 = data37.length;
for(let i8=0; i8<len8; i8++){
if(!(typeof data37[i8] == "number")){
const err88 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/world/path/points/" + i7+"/" + i8,schemaPath:"#/properties/steps/items/properties/phases/items/properties/world/properties/path/properties/points/items/items/type",keyword:"type",params:{type: "number"},message:"must be number"};
if(vErrors === null){
vErrors = [err88];
}
else {
vErrors.push(err88);
}
errors++;
}
}
}
else {
const err89 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/world/path/points/" + i7,schemaPath:"#/properties/steps/items/properties/phases/items/properties/world/properties/path/properties/points/items/type",keyword:"type",params:{type: "array"},message:"must be array"};
if(vErrors === null){
vErrors = [err89];
}
else {
vErrors.push(err89);
}
errors++;
}
}
}
else {
const err90 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/world/path/points",schemaPath:"#/properties/steps/items/properties/phases/items/properties/world/properties/path/properties/points/type",keyword:"type",params:{type: "array"},message:"must be array"};
if(vErrors === null){
vErrors = [err90];
}
else {
vErrors.push(err90);
}
errors++;
}
}
if(data35.radius !== undefined){
let data39 = data35.radius;
if(typeof data39 == "number"){
if(data39 <= 0 || isNaN(data39)){
const err91 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/world/path/radius",schemaPath:"#/properties/steps/items/properties/phases/items/properties/world/properties/path/properties/radius/exclusiveMinimum",keyword:"exclusiveMinimum",params:{comparison: ">", limit: 0},message:"must be > 0"};
if(vErrors === null){
vErrors = [err91];
}
else {
vErrors.push(err91);
}
errors++;
}
}
else {
const err92 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/world/path/radius",schemaPath:"#/properties/steps/items/properties/phases/items/properties/world/properties/path/properties/radius/type",keyword:"type",params:{type: "number"},message:"must be number"};
if(vErrors === null){
vErrors = [err92];
}
else {
vErrors.push(err92);
}
errors++;
}
}
if(data35.variant !== undefined){
if(!(validate11(data35.variant, {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/world/path/variant",parentData:data35,parentDataProperty:"variant",rootData}))){
vErrors = vErrors === null ? validate11.errors : vErrors.concat(validate11.errors);
errors = vErrors.length;
}
}
if(data35.auto !== undefined){
if(true !== data35.auto){
const err93 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/world/path/auto",schemaPath:"#/properties/steps/items/properties/phases/items/properties/world/properties/path/properties/auto/const",keyword:"const",params:{allowedValue: true},message:"must be equal to constant"};
if(vErrors === null){
vErrors = [err93];
}
else {
vErrors.push(err93);
}
errors++;
}
}
if(data35.bind !== undefined){
let data42 = data35.bind;
if(typeof data42 === "string"){
if(func2(data42) < 1){
const err94 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/world/path/bind",schemaPath:"#/properties/steps/items/properties/phases/items/properties/world/properties/path/properties/bind/minLength",keyword:"minLength",params:{limit: 1},message:"must NOT have fewer than 1 characters"};
if(vErrors === null){
vErrors = [err94];
}
else {
vErrors.push(err94);
}
errors++;
}
}
else {
const err95 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/world/path/bind",schemaPath:"#/properties/steps/items/properties/phases/items/properties/world/properties/path/properties/bind/type",keyword:"type",params:{type: "string"},message:"must be string"};
if(vErrors === null){
vErrors = [err95];
}
else {
vErrors.push(err95);
}
errors++;
}
}
}
else {
const err96 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/world/path",schemaPath:"#/properties/steps/items/properties/phases/items/properties/world/properties/path/type",keyword:"type",params:{type: "object"},message:"must be object"};
if(vErrors === null){
vErrors = [err96];
}
else {
vErrors.push(err96);
}
errors++;
}
}
if(data30.building !== undefined){
let data43 = data30.building;
if(data43 && typeof data43 == "object" && !Array.isArray(data43)){
if(data43.point === undefined){
const err97 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/world/building",schemaPath:"#/properties/steps/items/properties/phases/items/properties/world/properties/building/required",keyword:"required",params:{missingProperty: "point"},message:"must have required property '"+"point"+"'"};
if(vErrors === null){
vErrors = [err97];
}
else {
vErrors.push(err97);
}
errors++;
}
if(data43.radius === undefined){
const err98 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/world/building",schemaPath:"#/properties/steps/items/properties/phases/items/properties/world/properties/building/required",keyword:"required",params:{missingProperty: "radius"},message:"must have required property '"+"radius"+"'"};
if(vErrors === null){
vErrors = [err98];
}
else {
vErrors.push(err98);
}
errors++;
}
if(data43.variant === undefined){
const err99 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/world/building",schemaPath:"#/properties/steps/items/properties/phases/items/properties/world/properties/building/required",keyword:"required",params:{missingProperty: "variant"},message:"must have required property '"+"variant"+"'"};
if(vErrors === null){
vErrors = [err99];
}
else {
vErrors.push(err99);
}
errors++;
}
for(const key11 in data43){
if(!(((key11 === "point") || (key11 === "radius")) || (key11 === "variant"))){
const err100 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/world/building",schemaPath:"#/properties/steps/items/properties/phases/items/properties/world/properties/building/additionalProperties",keyword:"additionalProperties",params:{additionalProperty: key11},message:"must NOT have additional properties"};
if(vErrors === null){
vErrors = [err100];
}
else {
vErrors.push(err100);
}
errors++;
}
}
if(data43.point !== undefined){
let data44 = data43.point;
if(Array.isArray(data44)){
if(data44.length > 3){
const err101 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/world/building/point",schemaPath:"#/properties/steps/items/properties/phases/items/properties/world/properties/building/properties/point/maxItems",keyword:"maxItems",params:{limit: 3},message:"must NOT have more than 3 items"};
if(vErrors === null){
vErrors = [err101];
}
else {
vErrors.push(err101);
}
errors++;
}
if(data44.length < 3){
const err102 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/world/building/point",schemaPath:"#/properties/steps/items/properties/phases/items/properties/world/properties/building/properties/point/minItems",keyword:"minItems",params:{limit: 3},message:"must NOT have fewer than 3 items"};
if(vErrors === null){
vErrors = [err102];
}
else {
vErrors.push(err102);
}
errors++;
}
const len9 = data44.length;
for(let i9=0; i9<len9; i9++){
if(!(typeof data44[i9] == "number")){
const err103 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/world/building/point/" + i9,schemaPath:"#/properties/steps/items/properties/phases/items/properties/world/properties/building/properties/point/items/type",keyword:"type",params:{type: "number"},message:"must be number"};
if(vErrors === null){
vErrors = [err103];
}
else {
vErrors.push(err103);
}
errors++;
}
}
}
else {
const err104 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/world/building/point",schemaPath:"#/properties/steps/items/properties/phases/items/properties/world/properties/building/properties/point/type",keyword:"type",params:{type: "array"},message:"must be array"};
if(vErrors === null){
vErrors = [err104];
}
else {
vErrors.push(err104);
}
errors++;
}
}
if(data43.radius !== undefined){
let data46 = data43.radius;
if(typeof data46 == "number"){
if(data46 <= 0 || isNaN(data46)){
const err105 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/world/building/radius",schemaPath:"#/properties/steps/items/properties/phases/items/properties/world/properties/building/properties/radius/exclusiveMinimum",keyword:"exclusiveMinimum",params:{comparison: ">", limit: 0},message:"must be > 0"};
if(vErrors === null){
vErrors = [err105];
}
else {
vErrors.push(err105);
}
errors++;
}
}
else {
const err106 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/world/building/radius",schemaPath:"#/properties/steps/items/properties/phases/items/properties/world/properties/building/properties/radius/type",keyword:"type",params:{type: "number"},message:"must be number"};
if(vErrors === null){
vErrors = [err106];
}
else {
vErrors.push(err106);
}
errors++;
}
}
if(data43.variant !== undefined){
if(!(validate11(data43.variant, {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/world/building/variant",parentData:data43,parentDataProperty:"variant",rootData}))){
vErrors = vErrors === null ? validate11.errors : vErrors.concat(validate11.errors);
errors = vErrors.length;
}
}
}
else {
const err107 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/world/building",schemaPath:"#/properties/steps/items/properties/phases/items/properties/world/properties/building/type",keyword:"type",params:{type: "object"},message:"must be object"};
if(vErrors === null){
vErrors = [err107];
}
else {
vErrors.push(err107);
}
errors++;
}
}
if(data30.camera !== undefined){
let data48 = data30.camera;
if(data48 && typeof data48 == "object" && !Array.isArray(data48)){
if(data48.target === undefined){
const err108 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/world/camera",schemaPath:"#/properties/steps/items/properties/phases/items/properties/world/properties/camera/required",keyword:"required",params:{missingProperty: "target"},message:"must have required property '"+"target"+"'"};
if(vErrors === null){
vErrors = [err108];
}
else {
vErrors.push(err108);
}
errors++;
}
if(data48.distance === undefined){
const err109 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/world/camera",schemaPath:"#/properties/steps/items/properties/phases/items/properties/world/properties/camera/required",keyword:"required",params:{missingProperty: "distance"},message:"must have required property '"+"distance"+"'"};
if(vErrors === null){
vErrors = [err109];
}
else {
vErrors.push(err109);
}
errors++;
}
if(data48.yaw === undefined){
const err110 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/world/camera",schemaPath:"#/properties/steps/items/properties/phases/items/properties/world/properties/camera/required",keyword:"required",params:{missingProperty: "yaw"},message:"must have required property '"+"yaw"+"'"};
if(vErrors === null){
vErrors = [err110];
}
else {
vErrors.push(err110);
}
errors++;
}
if(data48.pitch === undefined){
const err111 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/world/camera",schemaPath:"#/properties/steps/items/properties/phases/items/properties/world/properties/camera/required",keyword:"required",params:{missingProperty: "pitch"},message:"must have required property '"+"pitch"+"'"};
if(vErrors === null){
vErrors = [err111];
}
else {
vErrors.push(err111);
}
errors++;
}
for(const key12 in data48){
if(!((((((key12 === "target") || (key12 === "distance")) || (key12 === "yaw")) || (key12 === "pitch")) || (key12 === "lookUp")) || (key12 === "accidentPath"))){
const err112 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/world/camera",schemaPath:"#/properties/steps/items/properties/phases/items/properties/world/properties/camera/additionalProperties",keyword:"additionalProperties",params:{additionalProperty: key12},message:"must NOT have additional properties"};
if(vErrors === null){
vErrors = [err112];
}
else {
vErrors.push(err112);
}
errors++;
}
}
if(data48.target !== undefined){
let data49 = data48.target;
if(Array.isArray(data49)){
if(data49.length > 3){
const err113 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/world/camera/target",schemaPath:"#/properties/steps/items/properties/phases/items/properties/world/properties/camera/properties/target/maxItems",keyword:"maxItems",params:{limit: 3},message:"must NOT have more than 3 items"};
if(vErrors === null){
vErrors = [err113];
}
else {
vErrors.push(err113);
}
errors++;
}
if(data49.length < 3){
const err114 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/world/camera/target",schemaPath:"#/properties/steps/items/properties/phases/items/properties/world/properties/camera/properties/target/minItems",keyword:"minItems",params:{limit: 3},message:"must NOT have fewer than 3 items"};
if(vErrors === null){
vErrors = [err114];
}
else {
vErrors.push(err114);
}
errors++;
}
const len10 = data49.length;
for(let i10=0; i10<len10; i10++){
if(!(typeof data49[i10] == "number")){
const err115 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/world/camera/target/" + i10,schemaPath:"#/properties/steps/items/properties/phases/items/properties/world/properties/camera/properties/target/items/type",keyword:"type",params:{type: "number"},message:"must be number"};
if(vErrors === null){
vErrors = [err115];
}
else {
vErrors.push(err115);
}
errors++;
}
}
}
else {
const err116 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/world/camera/target",schemaPath:"#/properties/steps/items/properties/phases/items/properties/world/properties/camera/properties/target/type",keyword:"type",params:{type: "array"},message:"must be array"};
if(vErrors === null){
vErrors = [err116];
}
else {
vErrors.push(err116);
}
errors++;
}
}
if(data48.distance !== undefined){
let data51 = data48.distance;
if(typeof data51 == "number"){
if(data51 <= 0 || isNaN(data51)){
const err117 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/world/camera/distance",schemaPath:"#/properties/steps/items/properties/phases/items/properties/world/properties/camera/properties/distance/exclusiveMinimum",keyword:"exclusiveMinimum",params:{comparison: ">", limit: 0},message:"must be > 0"};
if(vErrors === null){
vErrors = [err117];
}
else {
vErrors.push(err117);
}
errors++;
}
}
else {
const err118 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/world/camera/distance",schemaPath:"#/properties/steps/items/properties/phases/items/properties/world/properties/camera/properties/distance/type",keyword:"type",params:{type: "number"},message:"must be number"};
if(vErrors === null){
vErrors = [err118];
}
else {
vErrors.push(err118);
}
errors++;
}
}
if(data48.yaw !== undefined){
if(!(typeof data48.yaw == "number")){
const err119 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/world/camera/yaw",schemaPath:"#/properties/steps/items/properties/phases/items/properties/world/properties/camera/properties/yaw/type",keyword:"type",params:{type: "number"},message:"must be number"};
if(vErrors === null){
vErrors = [err119];
}
else {
vErrors.push(err119);
}
errors++;
}
}
if(data48.pitch !== undefined){
let data53 = data48.pitch;
if(typeof data53 == "number"){
if(data53 > 89 || isNaN(data53)){
const err120 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/world/camera/pitch",schemaPath:"#/properties/steps/items/properties/phases/items/properties/world/properties/camera/properties/pitch/maximum",keyword:"maximum",params:{comparison: "<=", limit: 89},message:"must be <= 89"};
if(vErrors === null){
vErrors = [err120];
}
else {
vErrors.push(err120);
}
errors++;
}
if(data53 < 5 || isNaN(data53)){
const err121 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/world/camera/pitch",schemaPath:"#/properties/steps/items/properties/phases/items/properties/world/properties/camera/properties/pitch/minimum",keyword:"minimum",params:{comparison: ">=", limit: 5},message:"must be >= 5"};
if(vErrors === null){
vErrors = [err121];
}
else {
vErrors.push(err121);
}
errors++;
}
}
else {
const err122 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/world/camera/pitch",schemaPath:"#/properties/steps/items/properties/phases/items/properties/world/properties/camera/properties/pitch/type",keyword:"type",params:{type: "number"},message:"must be number"};
if(vErrors === null){
vErrors = [err122];
}
else {
vErrors.push(err122);
}
errors++;
}
}
if(data48.lookUp !== undefined){
if(typeof data48.lookUp !== "boolean"){
const err123 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/world/camera/lookUp",schemaPath:"#/properties/steps/items/properties/phases/items/properties/world/properties/camera/properties/lookUp/type",keyword:"type",params:{type: "boolean"},message:"must be boolean"};
if(vErrors === null){
vErrors = [err123];
}
else {
vErrors.push(err123);
}
errors++;
}
}
if(data48.accidentPath !== undefined){
let data55 = data48.accidentPath;
if(data55 && typeof data55 == "object" && !Array.isArray(data55)){
if(data55.$ref === undefined){
const err124 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/world/camera/accidentPath",schemaPath:"#/properties/steps/items/properties/phases/items/properties/world/properties/camera/properties/accidentPath/required",keyword:"required",params:{missingProperty: "$ref"},message:"must have required property '"+"$ref"+"'"};
if(vErrors === null){
vErrors = [err124];
}
else {
vErrors.push(err124);
}
errors++;
}
for(const key13 in data55){
if(!(key13 === "$ref")){
const err125 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/world/camera/accidentPath",schemaPath:"#/properties/steps/items/properties/phases/items/properties/world/properties/camera/properties/accidentPath/additionalProperties",keyword:"additionalProperties",params:{additionalProperty: key13},message:"must NOT have additional properties"};
if(vErrors === null){
vErrors = [err125];
}
else {
vErrors.push(err125);
}
errors++;
}
}
if(data55.$ref !== undefined){
let data56 = data55.$ref;
if(typeof data56 === "string"){
if(func2(data56) < 1){
const err126 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/world/camera/accidentPath/$ref",schemaPath:"#/properties/steps/items/properties/phases/items/properties/world/properties/camera/properties/accidentPath/properties/%24ref/minLength",keyword:"minLength",params:{limit: 1},message:"must NOT have fewer than 1 characters"};
if(vErrors === null){
vErrors = [err126];
}
else {
vErrors.push(err126);
}
errors++;
}
}
else {
const err127 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/world/camera/accidentPath/$ref",schemaPath:"#/properties/steps/items/properties/phases/items/properties/world/properties/camera/properties/accidentPath/properties/%24ref/type",keyword:"type",params:{type: "string"},message:"must be string"};
if(vErrors === null){
vErrors = [err127];
}
else {
vErrors.push(err127);
}
errors++;
}
}
}
else {
const err128 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/world/camera/accidentPath",schemaPath:"#/properties/steps/items/properties/phases/items/properties/world/properties/camera/properties/accidentPath/type",keyword:"type",params:{type: "object"},message:"must be object"};
if(vErrors === null){
vErrors = [err128];
}
else {
vErrors.push(err128);
}
errors++;
}
}
}
else {
const err129 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/world/camera",schemaPath:"#/properties/steps/items/properties/phases/items/properties/world/properties/camera/type",keyword:"type",params:{type: "object"},message:"must be object"};
if(vErrors === null){
vErrors = [err129];
}
else {
vErrors.push(err129);
}
errors++;
}
}
if(data30.night !== undefined){
if(typeof data30.night !== "boolean"){
const err130 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/world/night",schemaPath:"#/properties/steps/items/properties/phases/items/properties/world/properties/night/type",keyword:"type",params:{type: "boolean"},message:"must be boolean"};
if(vErrors === null){
vErrors = [err130];
}
else {
vErrors.push(err130);
}
errors++;
}
}
}
else {
const err131 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/world",schemaPath:"#/properties/steps/items/properties/phases/items/properties/world/type",keyword:"type",params:{type: "object"},message:"must be object"};
if(vErrors === null){
vErrors = [err131];
}
else {
vErrors.push(err131);
}
errors++;
}
}
if(data20.until !== undefined){
if(!(validate15(data20.until, {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2+"/until",parentData:data20,parentDataProperty:"until",rootData}))){
vErrors = vErrors === null ? validate15.errors : vErrors.concat(validate15.errors);
errors = vErrors.length;
}
}
}
else {
const err132 = {instancePath:instancePath+"/steps/" + i1+"/phases/" + i2,schemaPath:"#/properties/steps/items/properties/phases/items/type",keyword:"type",params:{type: "object"},message:"must be object"};
if(vErrors === null){
vErrors = [err132];
}
else {
vErrors.push(err132);
}
errors++;
}
}
}
else {
const err133 = {instancePath:instancePath+"/steps/" + i1+"/phases",schemaPath:"#/properties/steps/items/properties/phases/type",keyword:"type",params:{type: "array"},message:"must be array"};
if(vErrors === null){
vErrors = [err133];
}
else {
vErrors.push(err133);
}
errors++;
}
}
if(data16.beforeCheck !== undefined){
let data59 = data16.beforeCheck;
if(Array.isArray(data59)){
const len11 = data59.length;
for(let i11=0; i11<len11; i11++){
let data60 = data59[i11];
const _errs129 = errors;
let valid39 = false;
let passing1 = null;
const _errs130 = errors;
if(data60 && typeof data60 == "object" && !Array.isArray(data60)){
if(data60.type === undefined){
const err134 = {instancePath:instancePath+"/steps/" + i1+"/beforeCheck/" + i11,schemaPath:"#/properties/steps/items/properties/beforeCheck/items/oneOf/0/required",keyword:"required",params:{missingProperty: "type"},message:"must have required property '"+"type"+"'"};
if(vErrors === null){
vErrors = [err134];
}
else {
vErrors.push(err134);
}
errors++;
}
if(data60.resource === undefined){
const err135 = {instancePath:instancePath+"/steps/" + i1+"/beforeCheck/" + i11,schemaPath:"#/properties/steps/items/properties/beforeCheck/items/oneOf/0/required",keyword:"required",params:{missingProperty: "resource"},message:"must have required property '"+"resource"+"'"};
if(vErrors === null){
vErrors = [err135];
}
else {
vErrors.push(err135);
}
errors++;
}
if(data60.bind === undefined){
const err136 = {instancePath:instancePath+"/steps/" + i1+"/beforeCheck/" + i11,schemaPath:"#/properties/steps/items/properties/beforeCheck/items/oneOf/0/required",keyword:"required",params:{missingProperty: "bind"},message:"must have required property '"+"bind"+"'"};
if(vErrors === null){
vErrors = [err136];
}
else {
vErrors.push(err136);
}
errors++;
}
if(data60.body === undefined){
const err137 = {instancePath:instancePath+"/steps/" + i1+"/beforeCheck/" + i11,schemaPath:"#/properties/steps/items/properties/beforeCheck/items/oneOf/0/required",keyword:"required",params:{missingProperty: "body"},message:"must have required property '"+"body"+"'"};
if(vErrors === null){
vErrors = [err137];
}
else {
vErrors.push(err137);
}
errors++;
}
for(const key14 in data60){
if(!((((key14 === "type") || (key14 === "resource")) || (key14 === "bind")) || (key14 === "body"))){
const err138 = {instancePath:instancePath+"/steps/" + i1+"/beforeCheck/" + i11,schemaPath:"#/properties/steps/items/properties/beforeCheck/items/oneOf/0/additionalProperties",keyword:"additionalProperties",params:{additionalProperty: key14},message:"must NOT have additional properties"};
if(vErrors === null){
vErrors = [err138];
}
else {
vErrors.push(err138);
}
errors++;
}
}
if(data60.type !== undefined){
if("create" !== data60.type){
const err139 = {instancePath:instancePath+"/steps/" + i1+"/beforeCheck/" + i11+"/type",schemaPath:"#/properties/steps/items/properties/beforeCheck/items/oneOf/0/properties/type/const",keyword:"const",params:{allowedValue: "create"},message:"must be equal to constant"};
if(vErrors === null){
vErrors = [err139];
}
else {
vErrors.push(err139);
}
errors++;
}
}
if(data60.resource !== undefined){
let data62 = data60.resource;
if(!((((data62 === "paths") || (data62 === "parcels")) || (data62 === "zones")) || (data62 === "buildings"))){
const err140 = {instancePath:instancePath+"/steps/" + i1+"/beforeCheck/" + i11+"/resource",schemaPath:"#/properties/steps/items/properties/beforeCheck/items/oneOf/0/properties/resource/enum",keyword:"enum",params:{allowedValues: schema11.properties.steps.items.properties.beforeCheck.items.oneOf[0].properties.resource.enum},message:"must be equal to one of the allowed values"};
if(vErrors === null){
vErrors = [err140];
}
else {
vErrors.push(err140);
}
errors++;
}
}
if(data60.bind !== undefined){
let data63 = data60.bind;
if(typeof data63 === "string"){
if(func2(data63) < 1){
const err141 = {instancePath:instancePath+"/steps/" + i1+"/beforeCheck/" + i11+"/bind",schemaPath:"#/properties/steps/items/properties/beforeCheck/items/oneOf/0/properties/bind/minLength",keyword:"minLength",params:{limit: 1},message:"must NOT have fewer than 1 characters"};
if(vErrors === null){
vErrors = [err141];
}
else {
vErrors.push(err141);
}
errors++;
}
}
else {
const err142 = {instancePath:instancePath+"/steps/" + i1+"/beforeCheck/" + i11+"/bind",schemaPath:"#/properties/steps/items/properties/beforeCheck/items/oneOf/0/properties/bind/type",keyword:"type",params:{type: "string"},message:"must be string"};
if(vErrors === null){
vErrors = [err142];
}
else {
vErrors.push(err142);
}
errors++;
}
}
if(data60.body !== undefined){
let data64 = data60.body;
if(data64 && typeof data64 == "object" && !Array.isArray(data64)){
for(const key15 in data64){
if(!(validate11(data64[key15], {instancePath:instancePath+"/steps/" + i1+"/beforeCheck/" + i11+"/body/" + key15.replace(/~/g, "~0").replace(/\//g, "~1"),parentData:data64,parentDataProperty:key15,rootData}))){
vErrors = vErrors === null ? validate11.errors : vErrors.concat(validate11.errors);
errors = vErrors.length;
}
}
}
else {
const err143 = {instancePath:instancePath+"/steps/" + i1+"/beforeCheck/" + i11+"/body",schemaPath:"#/properties/steps/items/properties/beforeCheck/items/oneOf/0/properties/body/type",keyword:"type",params:{type: "object"},message:"must be object"};
if(vErrors === null){
vErrors = [err143];
}
else {
vErrors.push(err143);
}
errors++;
}
}
}
else {
const err144 = {instancePath:instancePath+"/steps/" + i1+"/beforeCheck/" + i11,schemaPath:"#/properties/steps/items/properties/beforeCheck/items/oneOf/0/type",keyword:"type",params:{type: "object"},message:"must be object"};
if(vErrors === null){
vErrors = [err144];
}
else {
vErrors.push(err144);
}
errors++;
}
var _valid1 = _errs130 === errors;
if(_valid1){
valid39 = true;
passing1 = 0;
}
const _errs141 = errors;
if(data60 && typeof data60 == "object" && !Array.isArray(data60)){
if(data60.type === undefined){
const err145 = {instancePath:instancePath+"/steps/" + i1+"/beforeCheck/" + i11,schemaPath:"#/properties/steps/items/properties/beforeCheck/items/oneOf/1/required",keyword:"required",params:{missingProperty: "type"},message:"must have required property '"+"type"+"'"};
if(vErrors === null){
vErrors = [err145];
}
else {
vErrors.push(err145);
}
errors++;
}
if(data60.target === undefined){
const err146 = {instancePath:instancePath+"/steps/" + i1+"/beforeCheck/" + i11,schemaPath:"#/properties/steps/items/properties/beforeCheck/items/oneOf/1/required",keyword:"required",params:{missingProperty: "target"},message:"must have required property '"+"target"+"'"};
if(vErrors === null){
vErrors = [err146];
}
else {
vErrors.push(err146);
}
errors++;
}
for(const key16 in data60){
if(!((key16 === "type") || (key16 === "target"))){
const err147 = {instancePath:instancePath+"/steps/" + i1+"/beforeCheck/" + i11,schemaPath:"#/properties/steps/items/properties/beforeCheck/items/oneOf/1/additionalProperties",keyword:"additionalProperties",params:{additionalProperty: key16},message:"must NOT have additional properties"};
if(vErrors === null){
vErrors = [err147];
}
else {
vErrors.push(err147);
}
errors++;
}
}
if(data60.type !== undefined){
if("completeConstruction" !== data60.type){
const err148 = {instancePath:instancePath+"/steps/" + i1+"/beforeCheck/" + i11+"/type",schemaPath:"#/properties/steps/items/properties/beforeCheck/items/oneOf/1/properties/type/const",keyword:"const",params:{allowedValue: "completeConstruction"},message:"must be equal to constant"};
if(vErrors === null){
vErrors = [err148];
}
else {
vErrors.push(err148);
}
errors++;
}
}
if(data60.target !== undefined){
let data67 = data60.target;
if(typeof data67 === "string"){
if(func2(data67) < 1){
const err149 = {instancePath:instancePath+"/steps/" + i1+"/beforeCheck/" + i11+"/target",schemaPath:"#/properties/steps/items/properties/beforeCheck/items/oneOf/1/properties/target/minLength",keyword:"minLength",params:{limit: 1},message:"must NOT have fewer than 1 characters"};
if(vErrors === null){
vErrors = [err149];
}
else {
vErrors.push(err149);
}
errors++;
}
}
else {
const err150 = {instancePath:instancePath+"/steps/" + i1+"/beforeCheck/" + i11+"/target",schemaPath:"#/properties/steps/items/properties/beforeCheck/items/oneOf/1/properties/target/type",keyword:"type",params:{type: "string"},message:"must be string"};
if(vErrors === null){
vErrors = [err150];
}
else {
vErrors.push(err150);
}
errors++;
}
}
}
else {
const err151 = {instancePath:instancePath+"/steps/" + i1+"/beforeCheck/" + i11,schemaPath:"#/properties/steps/items/properties/beforeCheck/items/oneOf/1/type",keyword:"type",params:{type: "object"},message:"must be object"};
if(vErrors === null){
vErrors = [err151];
}
else {
vErrors.push(err151);
}
errors++;
}
var _valid1 = _errs141 === errors;
if(_valid1 && valid39){
valid39 = false;
passing1 = [passing1, 1];
}
else {
if(_valid1){
valid39 = true;
passing1 = 1;
}
const _errs147 = errors;
if(data60 && typeof data60 == "object" && !Array.isArray(data60)){
if(data60.type === undefined){
const err152 = {instancePath:instancePath+"/steps/" + i1+"/beforeCheck/" + i11,schemaPath:"#/properties/steps/items/properties/beforeCheck/items/oneOf/2/required",keyword:"required",params:{missingProperty: "type"},message:"must have required property '"+"type"+"'"};
if(vErrors === null){
vErrors = [err152];
}
else {
vErrors.push(err152);
}
errors++;
}
for(const key17 in data60){
if(!(key17 === "type")){
const err153 = {instancePath:instancePath+"/steps/" + i1+"/beforeCheck/" + i11,schemaPath:"#/properties/steps/items/properties/beforeCheck/items/oneOf/2/additionalProperties",keyword:"additionalProperties",params:{additionalProperty: key17},message:"must NOT have additional properties"};
if(vErrors === null){
vErrors = [err153];
}
else {
vErrors.push(err153);
}
errors++;
}
}
if(data60.type !== undefined){
if("reload" !== data60.type){
const err154 = {instancePath:instancePath+"/steps/" + i1+"/beforeCheck/" + i11+"/type",schemaPath:"#/properties/steps/items/properties/beforeCheck/items/oneOf/2/properties/type/const",keyword:"const",params:{allowedValue: "reload"},message:"must be equal to constant"};
if(vErrors === null){
vErrors = [err154];
}
else {
vErrors.push(err154);
}
errors++;
}
}
}
else {
const err155 = {instancePath:instancePath+"/steps/" + i1+"/beforeCheck/" + i11,schemaPath:"#/properties/steps/items/properties/beforeCheck/items/oneOf/2/type",keyword:"type",params:{type: "object"},message:"must be object"};
if(vErrors === null){
vErrors = [err155];
}
else {
vErrors.push(err155);
}
errors++;
}
var _valid1 = _errs147 === errors;
if(_valid1 && valid39){
valid39 = false;
passing1 = [passing1, 2];
}
else {
if(_valid1){
valid39 = true;
passing1 = 2;
}
const _errs151 = errors;
if(data60 && typeof data60 == "object" && !Array.isArray(data60)){
if(data60.type === undefined){
const err156 = {instancePath:instancePath+"/steps/" + i1+"/beforeCheck/" + i11,schemaPath:"#/properties/steps/items/properties/beforeCheck/items/oneOf/3/required",keyword:"required",params:{missingProperty: "type"},message:"must have required property '"+"type"+"'"};
if(vErrors === null){
vErrors = [err156];
}
else {
vErrors.push(err156);
}
errors++;
}
if(data60.scenario === undefined){
const err157 = {instancePath:instancePath+"/steps/" + i1+"/beforeCheck/" + i11,schemaPath:"#/properties/steps/items/properties/beforeCheck/items/oneOf/3/required",keyword:"required",params:{missingProperty: "scenario"},message:"must have required property '"+"scenario"+"'"};
if(vErrors === null){
vErrors = [err157];
}
else {
vErrors.push(err157);
}
errors++;
}
if(data60.action === undefined){
const err158 = {instancePath:instancePath+"/steps/" + i1+"/beforeCheck/" + i11,schemaPath:"#/properties/steps/items/properties/beforeCheck/items/oneOf/3/required",keyword:"required",params:{missingProperty: "action"},message:"must have required property '"+"action"+"'"};
if(vErrors === null){
vErrors = [err158];
}
else {
vErrors.push(err158);
}
errors++;
}
for(const key18 in data60){
if(!(((key18 === "type") || (key18 === "scenario")) || (key18 === "action"))){
const err159 = {instancePath:instancePath+"/steps/" + i1+"/beforeCheck/" + i11,schemaPath:"#/properties/steps/items/properties/beforeCheck/items/oneOf/3/additionalProperties",keyword:"additionalProperties",params:{additionalProperty: key18},message:"must NOT have additional properties"};
if(vErrors === null){
vErrors = [err159];
}
else {
vErrors.push(err159);
}
errors++;
}
}
if(data60.type !== undefined){
if("scenarioAction" !== data60.type){
const err160 = {instancePath:instancePath+"/steps/" + i1+"/beforeCheck/" + i11+"/type",schemaPath:"#/properties/steps/items/properties/beforeCheck/items/oneOf/3/properties/type/const",keyword:"const",params:{allowedValue: "scenarioAction"},message:"must be equal to constant"};
if(vErrors === null){
vErrors = [err160];
}
else {
vErrors.push(err160);
}
errors++;
}
}
if(data60.scenario !== undefined){
if(!(data60.scenario === "controls")){
const err161 = {instancePath:instancePath+"/steps/" + i1+"/beforeCheck/" + i11+"/scenario",schemaPath:"#/properties/steps/items/properties/beforeCheck/items/oneOf/3/properties/scenario/enum",keyword:"enum",params:{allowedValues: schema11.properties.steps.items.properties.beforeCheck.items.oneOf[3].properties.scenario.enum},message:"must be equal to one of the allowed values"};
if(vErrors === null){
vErrors = [err161];
}
else {
vErrors.push(err161);
}
errors++;
}
}
if(data60.action !== undefined){
let data71 = data60.action;
if(typeof data71 === "string"){
if(func2(data71) < 1){
const err162 = {instancePath:instancePath+"/steps/" + i1+"/beforeCheck/" + i11+"/action",schemaPath:"#/properties/steps/items/properties/beforeCheck/items/oneOf/3/properties/action/minLength",keyword:"minLength",params:{limit: 1},message:"must NOT have fewer than 1 characters"};
if(vErrors === null){
vErrors = [err162];
}
else {
vErrors.push(err162);
}
errors++;
}
}
else {
const err163 = {instancePath:instancePath+"/steps/" + i1+"/beforeCheck/" + i11+"/action",schemaPath:"#/properties/steps/items/properties/beforeCheck/items/oneOf/3/properties/action/type",keyword:"type",params:{type: "string"},message:"must be string"};
if(vErrors === null){
vErrors = [err163];
}
else {
vErrors.push(err163);
}
errors++;
}
}
}
else {
const err164 = {instancePath:instancePath+"/steps/" + i1+"/beforeCheck/" + i11,schemaPath:"#/properties/steps/items/properties/beforeCheck/items/oneOf/3/type",keyword:"type",params:{type: "object"},message:"must be object"};
if(vErrors === null){
vErrors = [err164];
}
else {
vErrors.push(err164);
}
errors++;
}
var _valid1 = _errs151 === errors;
if(_valid1 && valid39){
valid39 = false;
passing1 = [passing1, 3];
}
else {
if(_valid1){
valid39 = true;
passing1 = 3;
}
}
}
}
if(!valid39){
const err165 = {instancePath:instancePath+"/steps/" + i1+"/beforeCheck/" + i11,schemaPath:"#/properties/steps/items/properties/beforeCheck/items/oneOf",keyword:"oneOf",params:{passingSchemas: passing1},message:"must match exactly one schema in oneOf"};
if(vErrors === null){
vErrors = [err165];
}
else {
vErrors.push(err165);
}
errors++;
}
else {
errors = _errs129;
if(vErrors !== null){
if(_errs129){
vErrors.length = _errs129;
}
else {
vErrors = null;
}
}
}
}
}
else {
const err166 = {instancePath:instancePath+"/steps/" + i1+"/beforeCheck",schemaPath:"#/properties/steps/items/properties/beforeCheck/type",keyword:"type",params:{type: "array"},message:"must be array"};
if(vErrors === null){
vErrors = [err166];
}
else {
vErrors.push(err166);
}
errors++;
}
}
if(data16.complete !== undefined){
if(!(validate15(data16.complete, {instancePath:instancePath+"/steps/" + i1+"/complete",parentData:data16,parentDataProperty:"complete",rootData}))){
vErrors = vErrors === null ? validate15.errors : vErrors.concat(validate15.errors);
errors = vErrors.length;
}
}
if(data16.afterCheck !== undefined){
let data73 = data16.afterCheck;
if(Array.isArray(data73)){
const len12 = data73.length;
for(let i12=0; i12<len12; i12++){
let data74 = data73[i12];
const _errs162 = errors;
let valid47 = false;
let passing2 = null;
const _errs163 = errors;
if(data74 && typeof data74 == "object" && !Array.isArray(data74)){
if(data74.type === undefined){
const err167 = {instancePath:instancePath+"/steps/" + i1+"/afterCheck/" + i12,schemaPath:"#/properties/steps/items/properties/afterCheck/items/oneOf/0/required",keyword:"required",params:{missingProperty: "type"},message:"must have required property '"+"type"+"'"};
if(vErrors === null){
vErrors = [err167];
}
else {
vErrors.push(err167);
}
errors++;
}
if(data74.resource === undefined){
const err168 = {instancePath:instancePath+"/steps/" + i1+"/afterCheck/" + i12,schemaPath:"#/properties/steps/items/properties/afterCheck/items/oneOf/0/required",keyword:"required",params:{missingProperty: "resource"},message:"must have required property '"+"resource"+"'"};
if(vErrors === null){
vErrors = [err168];
}
else {
vErrors.push(err168);
}
errors++;
}
if(data74.bind === undefined){
const err169 = {instancePath:instancePath+"/steps/" + i1+"/afterCheck/" + i12,schemaPath:"#/properties/steps/items/properties/afterCheck/items/oneOf/0/required",keyword:"required",params:{missingProperty: "bind"},message:"must have required property '"+"bind"+"'"};
if(vErrors === null){
vErrors = [err169];
}
else {
vErrors.push(err169);
}
errors++;
}
if(data74.body === undefined){
const err170 = {instancePath:instancePath+"/steps/" + i1+"/afterCheck/" + i12,schemaPath:"#/properties/steps/items/properties/afterCheck/items/oneOf/0/required",keyword:"required",params:{missingProperty: "body"},message:"must have required property '"+"body"+"'"};
if(vErrors === null){
vErrors = [err170];
}
else {
vErrors.push(err170);
}
errors++;
}
for(const key19 in data74){
if(!((((key19 === "type") || (key19 === "resource")) || (key19 === "bind")) || (key19 === "body"))){
const err171 = {instancePath:instancePath+"/steps/" + i1+"/afterCheck/" + i12,schemaPath:"#/properties/steps/items/properties/afterCheck/items/oneOf/0/additionalProperties",keyword:"additionalProperties",params:{additionalProperty: key19},message:"must NOT have additional properties"};
if(vErrors === null){
vErrors = [err171];
}
else {
vErrors.push(err171);
}
errors++;
}
}
if(data74.type !== undefined){
if("create" !== data74.type){
const err172 = {instancePath:instancePath+"/steps/" + i1+"/afterCheck/" + i12+"/type",schemaPath:"#/properties/steps/items/properties/afterCheck/items/oneOf/0/properties/type/const",keyword:"const",params:{allowedValue: "create"},message:"must be equal to constant"};
if(vErrors === null){
vErrors = [err172];
}
else {
vErrors.push(err172);
}
errors++;
}
}
if(data74.resource !== undefined){
let data76 = data74.resource;
if(!((((data76 === "paths") || (data76 === "parcels")) || (data76 === "zones")) || (data76 === "buildings"))){
const err173 = {instancePath:instancePath+"/steps/" + i1+"/afterCheck/" + i12+"/resource",schemaPath:"#/properties/steps/items/properties/afterCheck/items/oneOf/0/properties/resource/enum",keyword:"enum",params:{allowedValues: schema11.properties.steps.items.properties.afterCheck.items.oneOf[0].properties.resource.enum},message:"must be equal to one of the allowed values"};
if(vErrors === null){
vErrors = [err173];
}
else {
vErrors.push(err173);
}
errors++;
}
}
if(data74.bind !== undefined){
let data77 = data74.bind;
if(typeof data77 === "string"){
if(func2(data77) < 1){
const err174 = {instancePath:instancePath+"/steps/" + i1+"/afterCheck/" + i12+"/bind",schemaPath:"#/properties/steps/items/properties/afterCheck/items/oneOf/0/properties/bind/minLength",keyword:"minLength",params:{limit: 1},message:"must NOT have fewer than 1 characters"};
if(vErrors === null){
vErrors = [err174];
}
else {
vErrors.push(err174);
}
errors++;
}
}
else {
const err175 = {instancePath:instancePath+"/steps/" + i1+"/afterCheck/" + i12+"/bind",schemaPath:"#/properties/steps/items/properties/afterCheck/items/oneOf/0/properties/bind/type",keyword:"type",params:{type: "string"},message:"must be string"};
if(vErrors === null){
vErrors = [err175];
}
else {
vErrors.push(err175);
}
errors++;
}
}
if(data74.body !== undefined){
let data78 = data74.body;
if(data78 && typeof data78 == "object" && !Array.isArray(data78)){
for(const key20 in data78){
if(!(validate11(data78[key20], {instancePath:instancePath+"/steps/" + i1+"/afterCheck/" + i12+"/body/" + key20.replace(/~/g, "~0").replace(/\//g, "~1"),parentData:data78,parentDataProperty:key20,rootData}))){
vErrors = vErrors === null ? validate11.errors : vErrors.concat(validate11.errors);
errors = vErrors.length;
}
}
}
else {
const err176 = {instancePath:instancePath+"/steps/" + i1+"/afterCheck/" + i12+"/body",schemaPath:"#/properties/steps/items/properties/afterCheck/items/oneOf/0/properties/body/type",keyword:"type",params:{type: "object"},message:"must be object"};
if(vErrors === null){
vErrors = [err176];
}
else {
vErrors.push(err176);
}
errors++;
}
}
}
else {
const err177 = {instancePath:instancePath+"/steps/" + i1+"/afterCheck/" + i12,schemaPath:"#/properties/steps/items/properties/afterCheck/items/oneOf/0/type",keyword:"type",params:{type: "object"},message:"must be object"};
if(vErrors === null){
vErrors = [err177];
}
else {
vErrors.push(err177);
}
errors++;
}
var _valid2 = _errs163 === errors;
if(_valid2){
valid47 = true;
passing2 = 0;
}
const _errs174 = errors;
if(data74 && typeof data74 == "object" && !Array.isArray(data74)){
if(data74.type === undefined){
const err178 = {instancePath:instancePath+"/steps/" + i1+"/afterCheck/" + i12,schemaPath:"#/properties/steps/items/properties/afterCheck/items/oneOf/1/required",keyword:"required",params:{missingProperty: "type"},message:"must have required property '"+"type"+"'"};
if(vErrors === null){
vErrors = [err178];
}
else {
vErrors.push(err178);
}
errors++;
}
if(data74.target === undefined){
const err179 = {instancePath:instancePath+"/steps/" + i1+"/afterCheck/" + i12,schemaPath:"#/properties/steps/items/properties/afterCheck/items/oneOf/1/required",keyword:"required",params:{missingProperty: "target"},message:"must have required property '"+"target"+"'"};
if(vErrors === null){
vErrors = [err179];
}
else {
vErrors.push(err179);
}
errors++;
}
for(const key21 in data74){
if(!((key21 === "type") || (key21 === "target"))){
const err180 = {instancePath:instancePath+"/steps/" + i1+"/afterCheck/" + i12,schemaPath:"#/properties/steps/items/properties/afterCheck/items/oneOf/1/additionalProperties",keyword:"additionalProperties",params:{additionalProperty: key21},message:"must NOT have additional properties"};
if(vErrors === null){
vErrors = [err180];
}
else {
vErrors.push(err180);
}
errors++;
}
}
if(data74.type !== undefined){
if("completeConstruction" !== data74.type){
const err181 = {instancePath:instancePath+"/steps/" + i1+"/afterCheck/" + i12+"/type",schemaPath:"#/properties/steps/items/properties/afterCheck/items/oneOf/1/properties/type/const",keyword:"const",params:{allowedValue: "completeConstruction"},message:"must be equal to constant"};
if(vErrors === null){
vErrors = [err181];
}
else {
vErrors.push(err181);
}
errors++;
}
}
if(data74.target !== undefined){
let data81 = data74.target;
if(typeof data81 === "string"){
if(func2(data81) < 1){
const err182 = {instancePath:instancePath+"/steps/" + i1+"/afterCheck/" + i12+"/target",schemaPath:"#/properties/steps/items/properties/afterCheck/items/oneOf/1/properties/target/minLength",keyword:"minLength",params:{limit: 1},message:"must NOT have fewer than 1 characters"};
if(vErrors === null){
vErrors = [err182];
}
else {
vErrors.push(err182);
}
errors++;
}
}
else {
const err183 = {instancePath:instancePath+"/steps/" + i1+"/afterCheck/" + i12+"/target",schemaPath:"#/properties/steps/items/properties/afterCheck/items/oneOf/1/properties/target/type",keyword:"type",params:{type: "string"},message:"must be string"};
if(vErrors === null){
vErrors = [err183];
}
else {
vErrors.push(err183);
}
errors++;
}
}
}
else {
const err184 = {instancePath:instancePath+"/steps/" + i1+"/afterCheck/" + i12,schemaPath:"#/properties/steps/items/properties/afterCheck/items/oneOf/1/type",keyword:"type",params:{type: "object"},message:"must be object"};
if(vErrors === null){
vErrors = [err184];
}
else {
vErrors.push(err184);
}
errors++;
}
var _valid2 = _errs174 === errors;
if(_valid2 && valid47){
valid47 = false;
passing2 = [passing2, 1];
}
else {
if(_valid2){
valid47 = true;
passing2 = 1;
}
const _errs180 = errors;
if(data74 && typeof data74 == "object" && !Array.isArray(data74)){
if(data74.type === undefined){
const err185 = {instancePath:instancePath+"/steps/" + i1+"/afterCheck/" + i12,schemaPath:"#/properties/steps/items/properties/afterCheck/items/oneOf/2/required",keyword:"required",params:{missingProperty: "type"},message:"must have required property '"+"type"+"'"};
if(vErrors === null){
vErrors = [err185];
}
else {
vErrors.push(err185);
}
errors++;
}
for(const key22 in data74){
if(!(key22 === "type")){
const err186 = {instancePath:instancePath+"/steps/" + i1+"/afterCheck/" + i12,schemaPath:"#/properties/steps/items/properties/afterCheck/items/oneOf/2/additionalProperties",keyword:"additionalProperties",params:{additionalProperty: key22},message:"must NOT have additional properties"};
if(vErrors === null){
vErrors = [err186];
}
else {
vErrors.push(err186);
}
errors++;
}
}
if(data74.type !== undefined){
if("reload" !== data74.type){
const err187 = {instancePath:instancePath+"/steps/" + i1+"/afterCheck/" + i12+"/type",schemaPath:"#/properties/steps/items/properties/afterCheck/items/oneOf/2/properties/type/const",keyword:"const",params:{allowedValue: "reload"},message:"must be equal to constant"};
if(vErrors === null){
vErrors = [err187];
}
else {
vErrors.push(err187);
}
errors++;
}
}
}
else {
const err188 = {instancePath:instancePath+"/steps/" + i1+"/afterCheck/" + i12,schemaPath:"#/properties/steps/items/properties/afterCheck/items/oneOf/2/type",keyword:"type",params:{type: "object"},message:"must be object"};
if(vErrors === null){
vErrors = [err188];
}
else {
vErrors.push(err188);
}
errors++;
}
var _valid2 = _errs180 === errors;
if(_valid2 && valid47){
valid47 = false;
passing2 = [passing2, 2];
}
else {
if(_valid2){
valid47 = true;
passing2 = 2;
}
const _errs184 = errors;
if(data74 && typeof data74 == "object" && !Array.isArray(data74)){
if(data74.type === undefined){
const err189 = {instancePath:instancePath+"/steps/" + i1+"/afterCheck/" + i12,schemaPath:"#/properties/steps/items/properties/afterCheck/items/oneOf/3/required",keyword:"required",params:{missingProperty: "type"},message:"must have required property '"+"type"+"'"};
if(vErrors === null){
vErrors = [err189];
}
else {
vErrors.push(err189);
}
errors++;
}
if(data74.scenario === undefined){
const err190 = {instancePath:instancePath+"/steps/" + i1+"/afterCheck/" + i12,schemaPath:"#/properties/steps/items/properties/afterCheck/items/oneOf/3/required",keyword:"required",params:{missingProperty: "scenario"},message:"must have required property '"+"scenario"+"'"};
if(vErrors === null){
vErrors = [err190];
}
else {
vErrors.push(err190);
}
errors++;
}
if(data74.action === undefined){
const err191 = {instancePath:instancePath+"/steps/" + i1+"/afterCheck/" + i12,schemaPath:"#/properties/steps/items/properties/afterCheck/items/oneOf/3/required",keyword:"required",params:{missingProperty: "action"},message:"must have required property '"+"action"+"'"};
if(vErrors === null){
vErrors = [err191];
}
else {
vErrors.push(err191);
}
errors++;
}
for(const key23 in data74){
if(!(((key23 === "type") || (key23 === "scenario")) || (key23 === "action"))){
const err192 = {instancePath:instancePath+"/steps/" + i1+"/afterCheck/" + i12,schemaPath:"#/properties/steps/items/properties/afterCheck/items/oneOf/3/additionalProperties",keyword:"additionalProperties",params:{additionalProperty: key23},message:"must NOT have additional properties"};
if(vErrors === null){
vErrors = [err192];
}
else {
vErrors.push(err192);
}
errors++;
}
}
if(data74.type !== undefined){
if("scenarioAction" !== data74.type){
const err193 = {instancePath:instancePath+"/steps/" + i1+"/afterCheck/" + i12+"/type",schemaPath:"#/properties/steps/items/properties/afterCheck/items/oneOf/3/properties/type/const",keyword:"const",params:{allowedValue: "scenarioAction"},message:"must be equal to constant"};
if(vErrors === null){
vErrors = [err193];
}
else {
vErrors.push(err193);
}
errors++;
}
}
if(data74.scenario !== undefined){
if(!(data74.scenario === "controls")){
const err194 = {instancePath:instancePath+"/steps/" + i1+"/afterCheck/" + i12+"/scenario",schemaPath:"#/properties/steps/items/properties/afterCheck/items/oneOf/3/properties/scenario/enum",keyword:"enum",params:{allowedValues: schema11.properties.steps.items.properties.afterCheck.items.oneOf[3].properties.scenario.enum},message:"must be equal to one of the allowed values"};
if(vErrors === null){
vErrors = [err194];
}
else {
vErrors.push(err194);
}
errors++;
}
}
if(data74.action !== undefined){
let data85 = data74.action;
if(typeof data85 === "string"){
if(func2(data85) < 1){
const err195 = {instancePath:instancePath+"/steps/" + i1+"/afterCheck/" + i12+"/action",schemaPath:"#/properties/steps/items/properties/afterCheck/items/oneOf/3/properties/action/minLength",keyword:"minLength",params:{limit: 1},message:"must NOT have fewer than 1 characters"};
if(vErrors === null){
vErrors = [err195];
}
else {
vErrors.push(err195);
}
errors++;
}
}
else {
const err196 = {instancePath:instancePath+"/steps/" + i1+"/afterCheck/" + i12+"/action",schemaPath:"#/properties/steps/items/properties/afterCheck/items/oneOf/3/properties/action/type",keyword:"type",params:{type: "string"},message:"must be string"};
if(vErrors === null){
vErrors = [err196];
}
else {
vErrors.push(err196);
}
errors++;
}
}
}
else {
const err197 = {instancePath:instancePath+"/steps/" + i1+"/afterCheck/" + i12,schemaPath:"#/properties/steps/items/properties/afterCheck/items/oneOf/3/type",keyword:"type",params:{type: "object"},message:"must be object"};
if(vErrors === null){
vErrors = [err197];
}
else {
vErrors.push(err197);
}
errors++;
}
var _valid2 = _errs184 === errors;
if(_valid2 && valid47){
valid47 = false;
passing2 = [passing2, 3];
}
else {
if(_valid2){
valid47 = true;
passing2 = 3;
}
}
}
}
if(!valid47){
const err198 = {instancePath:instancePath+"/steps/" + i1+"/afterCheck/" + i12,schemaPath:"#/properties/steps/items/properties/afterCheck/items/oneOf",keyword:"oneOf",params:{passingSchemas: passing2},message:"must match exactly one schema in oneOf"};
if(vErrors === null){
vErrors = [err198];
}
else {
vErrors.push(err198);
}
errors++;
}
else {
errors = _errs162;
if(vErrors !== null){
if(_errs162){
vErrors.length = _errs162;
}
else {
vErrors = null;
}
}
}
}
}
else {
const err199 = {instancePath:instancePath+"/steps/" + i1+"/afterCheck",schemaPath:"#/properties/steps/items/properties/afterCheck/type",keyword:"type",params:{type: "array"},message:"must be array"};
if(vErrors === null){
vErrors = [err199];
}
else {
vErrors.push(err199);
}
errors++;
}
}
}
else {
const err200 = {instancePath:instancePath+"/steps/" + i1,schemaPath:"#/properties/steps/items/type",keyword:"type",params:{type: "object"},message:"must be object"};
if(vErrors === null){
vErrors = [err200];
}
else {
vErrors.push(err200);
}
errors++;
}
}
}
else {
const err201 = {instancePath:instancePath+"/steps",schemaPath:"#/properties/steps/type",keyword:"type",params:{type: "array"},message:"must be array"};
if(vErrors === null){
vErrors = [err201];
}
else {
vErrors.push(err201);
}
errors++;
}
}
}
else {
const err202 = {instancePath,schemaPath:"#/type",keyword:"type",params:{type: "object"},message:"must be object"};
if(vErrors === null){
vErrors = [err202];
}
else {
vErrors.push(err202);
}
errors++;
}
validate10.errors = vErrors;
return errors === 0;
}

